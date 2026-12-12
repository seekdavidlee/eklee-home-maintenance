using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Eklee.HomeMaintenance.Tests;

public sealed class ReminderContractTests
{
    private const string SmtpPath = "/api/reminders/smtp";
    private static readonly SmtpSettingsRequest Smtp = new("smtp-user", "send@example.test", "receive@example.test", "test-only-secret", Server: "mail.example.test");
    private static readonly ActivityReminderRequest Reminder = new(0, 9, "America/New_York");

    [Fact]
    public async Task SmtpServerIsRequired()
    {
        using var factory = EnabledFactory();
        using var client = factory.AuthorizedClient();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PutAsJsonAsync(SmtpPath, Smtp with { Server = null })).StatusCode);
    }

    [Fact]
    public async Task FeatureIsDisabledByDefaultAndSmtpIsAdminOnly()
    {
        using var disabled = new ApiFactory();
        using var disabledAdmin = disabled.AuthorizedClient();
        Assert.Equal(new ReminderFeatureStatus(false, false), await disabledAdmin.GetFromJsonAsync<ReminderFeatureStatus>("/api/reminders/status"));
        Assert.Equal(HttpStatusCode.NotFound, (await disabledAdmin.PutAsJsonAsync(SmtpPath, Smtp)).StatusCode);

        using var factory = EnabledFactory();
        using var anonymous = factory.CreateClient();
        var memberId = Guid.NewGuid().ToString();
        using var member = factory.AuthorizedClient(factory.Token([new("tid", ApiFactory.Tenant), new("oid", memberId), new("scp", ApiFactory.Scope)]));
        using var admin = factory.AuthorizedClient();
        await member.PostAsync("/api/access/requests", null);
        var request = Assert.Single((await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests"))!.Items);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/access/requests/{request.Id}/approve", null)).StatusCode);
        Assert.Equal(new ReminderFeatureStatus(true, false), await member.GetFromJsonAsync<ReminderFeatureStatus>("/api/reminders/status"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(SmtpPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(SmtpPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync(SmtpPath, Smtp)).StatusCode);
    }

    [Fact]
    public async Task SmtpUpdatesOmitTheSecretAndAllowRotation()
    {
        using var factory = EnabledFactory();
        using var client = factory.AuthorizedClient();
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync(SmtpPath)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PutAsJsonAsync(SmtpPath, Smtp with { Secret = null })).StatusCode);
        var configured = await client.PutAsJsonAsync(SmtpPath, Smtp);
        Assert.Equal(HttpStatusCode.OK, configured.StatusCode);
        Assert.Equal(587, (await client.GetFromJsonAsync<SmtpSettings>(SmtpPath))!.Port);
        Assert.Equal("mail.example.test", (await client.GetFromJsonAsync<SmtpSettings>(SmtpPath))!.Server);
        Assert.DoesNotContain("secret", await configured.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        var saved = await ReadCiphertextAsync(factory);
        Assert.DoesNotContain(Smtp.Secret!, System.Text.Encoding.UTF8.GetString(saved));
        Assert.Equal(new ReminderFeatureStatus(true, true), await client.GetFromJsonAsync<ReminderFeatureStatus>("/api/reminders/status"));

        var edit = await client.PutAsJsonAsync(SmtpPath, Smtp with { Recipient = "new@example.test", Secret = null, Port = 2525 });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        Assert.Equal(2525, (await client.GetFromJsonAsync<SmtpSettings>(SmtpPath))!.Port);
        var preserved = await ReadCiphertextAsync(factory);
        Assert.Equal<byte>(saved, preserved);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(SmtpPath,
            Smtp with { Recipient = "new@example.test", Secret = "replacement-test-value" })).StatusCode);
        var replacement = await ReadCiphertextAsync(factory);
        Assert.False(Enumerable.SequenceEqual(saved, replacement));
        var read = await client.GetStringAsync(SmtpPath);
        Assert.Contains("new@example.test", read);
        Assert.DoesNotContain("secret", read, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("replacement-test-value", read);
    }

    [Fact]
    public async Task ExistingSettingsWithoutServerStayUnconfiguredUntilSaved()
    {
        using var factory = EnabledFactory();
        using var client = factory.AuthorizedClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(SmtpPath, Smtp)).StatusCode);
        var saved = await ReadCiphertextAsync(factory);
        await using (var connection = await factory.Storage.OpenAsync())
        {
            using var command = SqliteDatabase.Command(connection, null, "UPDATE ReminderSmtp SET Server = ''; ");
            await command.ExecuteNonQueryAsync();
        }
        Assert.Equal(new ReminderFeatureStatus(true, false), await client.GetFromJsonAsync<ReminderFeatureStatus>("/api/reminders/status"));
        Assert.Equal("", (await client.GetFromJsonAsync<SmtpSettings>(SmtpPath))!.Server);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(SmtpPath, Smtp with { Server = " new.example.test ", Secret = null })).StatusCode);
        Assert.Equal("new.example.test", (await client.GetFromJsonAsync<SmtpSettings>(SmtpPath))!.Server);
        Assert.Equal<byte>(saved, await ReadCiphertextAsync(factory));
        Assert.Equal(new ReminderFeatureStatus(true, true), await client.GetFromJsonAsync<ReminderFeatureStatus>("/api/reminders/status"));
    }

    [Fact]
    public async Task RemindersRequireSmtpAndSupportAtMostFivePerActivity()
    {
        using var factory = EnabledFactory();
        using var client = factory.AuthorizedClient();
        var activity = await factory.Storage.Activities.CreateAsync(new("Test activity", null));
        var path = $"/api/activities/{activity.Id}/reminders";
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path, Reminder)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(SmtpPath, Smtp)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync(path, Reminder with { LocalHour = 24 })).StatusCode);
        using var implicitDefault = await client.PostAsJsonAsync(path, new { Reminder.DaysBefore, Reminder.LocalHour, Reminder.TimeZone });
        Assert.Equal(HttpStatusCode.Created, implicitDefault.StatusCode);
        for (var index = 1; index < 5; index++)
        {
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(path, Reminder with { DaysBefore = index })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync(path, Reminder)).StatusCode);
        var reminders = (await client.GetFromJsonAsync<ActivityReminder[]>(path))!;
        Assert.Equal(5, reminders.Length);
        Assert.All(reminders, reminder => Assert.False(reminder.Recurring));
        var editPath = $"{path}/{reminders[0].Id}";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(editPath, Reminder with { LocalHour = 17, Recurring = true })).StatusCode);
        var edited = (await client.GetFromJsonAsync<ActivityReminder>(editPath))!;
        Assert.Equal(17, edited.LocalHour);
        Assert.True(edited.Recurring);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(editPath)).StatusCode);
        Assert.Equal(4, (await client.GetFromJsonAsync<ActivityReminder[]>(path))!.Length);

        await using var connection = await factory.Storage.OpenAsync();
        using var corrupt = SqliteDatabase.Command(connection, null, "UPDATE ReminderSmtp SET ProtectedSecret = X'00';");
        await corrupt.ExecuteNonQueryAsync();
        Assert.Equal(new ReminderFeatureStatus(true, false), await client.GetFromJsonAsync<ReminderFeatureStatus>("/api/reminders/status"));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"{path}/{reminders[1].Id}", Reminder)).StatusCode);
        Assert.Equal(4, (await client.GetFromJsonAsync<ActivityReminder[]>(path))!.Length);
    }

    private static ApiFactory EnabledFactory() => new(overrides: new()
    {
        ["EmailReminders:Enabled"] = "true",
        ["EmailReminders:EncryptionKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
    });

    private static async Task<byte[]> ReadCiphertextAsync(ApiFactory factory)
    {
        await using var connection = await factory.Storage.OpenAsync();
        using var command = SqliteDatabase.Command(connection, null, "SELECT ProtectedSecret FROM ReminderSmtp;");
        return Assert.IsType<byte[]>(await command.ExecuteScalarAsync());
    }
}

public sealed class ReminderRecipientTests : IDisposable
{
    private readonly SqliteFixture fixture = new();
    private readonly ReminderSettingsService settings;

    public ReminderRecipientTests()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EmailReminders:Enabled"] = "true",
            ["EmailReminders:EncryptionKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        }).Build();
        settings = new ReminderSettingsService(fixture.Database, configuration);
    }

    [Fact]
    public async Task FiveRecipientsPersistAndReachTheReminderMailer()
    {
        const string input = "one@example.test, two@example.test,three@example.test, four@example.test,five@example.test";
        const string expected = "one@example.test, two@example.test, three@example.test, four@example.test, five@example.test";
        var saved = await settings.SaveSmtpAsync(new("user", "sender@example.test", input, "secret", 2525, "mail.example.test"), default);
        Assert.Equal(expected, saved.Recipient);
        Assert.Equal(2525, saved.Port);
        Assert.Equal(saved, await settings.GetSmtpAsync(default));
        using var message = new System.Net.Mail.MailMessage("sender@example.test", saved.Recipient);
        Assert.Equal(5, message.To.Count);

        var activity = await fixture.Activities.CreateAsync(new("Inspection", null, new(1, "months", "2026-12-05")));
        await settings.SaveAsync(activity.Id, null, new(0, 9, "America/New_York"), default);
        var mailer = new RecordingMailer();
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);
        var outcome = await job.RunAsync(new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero), default);
        Assert.Equal("Succeeded", outcome.Status);
        Assert.Equal(expected, mailer.Recipient);
        Assert.Equal(2525, mailer.Port);
        Assert.Equal("mail.example.test", mailer.Server);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(65535)]
    public async Task BoundaryPortsPersist(int port)
    {
        var saved = await settings.SaveSmtpAsync(new("user", "sender@example.test", "recipient@example.test", "secret", port, "mail.example.test"), default);
        Assert.Equal(port, saved.Port);
        Assert.Equal(saved, await settings.GetSmtpAsync(default));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(65536)]
    public async Task InvalidPortsAreRejected(int port)
    {
        await SqliteFixture.ErrorAsync(422, () => settings.SaveSmtpAsync(new("user", "sender@example.test", "recipient@example.test", "secret", port, "mail.example.test"), default));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://mail.example.test")]
    [InlineData("mail.example.test:587")]
    [InlineData("mail.example.test/path")]
    [InlineData("mail.example.test\nother")]
    public async Task InvalidServersAreRejected(string? server)
    {
        await SqliteFixture.ErrorAsync(422, () => settings.SaveSmtpAsync(new("user", "sender@example.test", "recipient@example.test", "secret", Server: server), default));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("one@example.test,")]
    [InlineData("one@example.test,,two@example.test")]
    [InlineData("one@example.test,invalid")]
    [InlineData("one@example.test,\ntwo@example.test")]
    [InlineData("one@example.test,two@example.test,three@example.test,four@example.test,five@example.test,six@example.test")]
    public async Task InvalidRecipientListsAreRejected(string? recipients)
    {
        await SqliteFixture.ErrorAsync(422, () => settings.SaveSmtpAsync(new("user", "sender@example.test", recipients, "secret", Server: "mail.example.test"), default));
    }

    public void Dispose() => fixture.Dispose();

    private sealed class RecordingMailer : IReminderMailer
    {
        public string? Recipient { get; private set; }
        public string? Server { get; private set; }
        public int Port { get; private set; }

        public Task SendAsync(string server, string username, string secret, string sender, string recipient, string html, int port, CancellationToken cancellationToken)
        {
            Server = server;
            Recipient = recipient;
            Port = port;
            return Task.CompletedTask;
        }
    }
}