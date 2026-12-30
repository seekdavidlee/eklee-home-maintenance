using System.Net;
using System.Net.Http.Json;
using System.Diagnostics;
using System.Text.Json;
using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Eklee.HomeMaintenance.Tests;

public sealed class DatabaseBackupServiceTests : IDisposable
{
    private readonly SqliteFixture fixture = new();
    private readonly FakeBackupStore store = new();
    private readonly JobExecutionGate jobs = new();
    private readonly BackupApplicationVersion version = new(new Version(0, 4, 0));

    [Fact]
    public void EmbeddedBackupVersionMatchesReleaseManifest()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Eklee.HomeMaintenance.UI/package.json"));
        using var manifest = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(manifest.RootElement.GetProperty("version").GetString(), BackupApplicationVersion.FromReleaseManifest().Value.ToString());
    }

    [Fact]
    public async Task BackupEndpointsRequireAdminAndWorkOutsideDevMode()
    {
        using var factory = new ApiFactory(environment: "Production", customize: services => services.AddSingleton<IDatabaseBackupStore>(store));
        using var anonymous = factory.CreateClient();
        using var admin = factory.AuthorizedClient();
        var memberId = Guid.NewGuid().ToString();
        using var member = factory.AuthorizedClient(factory.Token([new("tid", ApiFactory.Tenant), new("oid", memberId), new("scp", ApiFactory.Scope)]));
        await member.PostAsync("/api/access/requests", null);
        var request = Assert.Single((await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests"))!.Items);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/access/requests/{request.Id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/database/backups")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/database/backups")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync("/api/database/backups", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync("/api/database/backups/123/restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.DeleteAsync("/api/database/backups/123")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync("/api/database/backups/123")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync("/api/database/backups", null)).StatusCode);
        var backup = Assert.Single((await admin.GetFromJsonAsync<DatabaseBackupSummary[]>("/api/database/backups"))!);
        Assert.Equal(BackupApplicationVersion.FromReleaseManifest().Value.ToString(2), backup.RestoreSeries);
        Assert.True(backup.IsVersionCompatible);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/database/backups/{backup.Id}/restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.DeleteAsync("/api/database/backups/invalid")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/database/backups/{backup.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/database/backups/{backup.Id}")).StatusCode);
        Assert.DoesNotContain((await admin.GetFromJsonAsync<DatabaseBackupSummary[]>("/api/database/backups"))!, item => item.Id == backup.Id);
    }

    [Fact]
    public async Task RestoreRecoversRecordsAndPreservesCurrentDatabase()
    {
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        var keys = new IntegrationKeyService(fixture.Database, TimeProvider.System);
        var created = await keys.CreateAsync("homeapp", true, false, default);
        var activity = await fixture.Activities.CreateAsync(new("Before", null));
        await fixture.Entries.CreateAsync(new(activity.Id, "2026-12-12", "Original"));
        await service.CreateAsync(default);
        var backup = Assert.Single(await service.ListAsync(default));
        Assert.True(await keys.RevokeAsync(created.Metadata.Id, default));
        await fixture.Activities.UpdateAsync(activity.Id, new("After", null));

        await service.RestoreAsync(backup.Id, default);

        Assert.Equal("Before", (await fixture.Activities.GetAsync(activity.Id)).Name);
        Assert.Equal("Original", Assert.Single((await fixture.Entries.ListAsync(new())).Items).Notes);
        Assert.Null(await keys.VerifyAsync(created.Key, default));
        Assert.True(Assert.Single((await keys.ListAsync(1, 20, default)).Items).Revoked);
        Assert.True(await fixture.Database.HealthAsync());
        var rollback = Assert.Single(await service.ListAsync(default), item => item.Kind == "rollback");
        await service.RestoreAsync(rollback.Id, default);
        Assert.Equal("After", (await fixture.Activities.GetAsync(activity.Id)).Name);
    }

    [Fact]
    public async Task CorruptBackupAndFailedRollbackDoNotReplaceLiveData()
    {
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        var activity = await fixture.Activities.CreateAsync(new("Current", null));
        await service.CreateAsync(default);
        var backup = Assert.Single(await service.ListAsync(default));
        store.Items[backup.Id] = ("manual", [1, 2, 3]);
        var error = await Assert.ThrowsAsync<ApiException>(() => service.RestoreAsync(backup.Id, default));
        Assert.Equal(422, error.StatusCode);
        Assert.Equal("Current", (await fixture.Activities.GetAsync(activity.Id)).Name);

        await service.CreateAsync(default);
        var valid = (await service.ListAsync(default)).First(item => item.Id != backup.Id);
        store.FailUploads = true;
        var unavailable = await Assert.ThrowsAsync<ApiException>(() => service.RestoreAsync(valid.Id, default));
        Assert.Equal(503, unavailable.StatusCode);
        Assert.Equal("Current", (await fixture.Activities.GetAsync(activity.Id)).Name);
    }

    [Fact]
    public async Task RestoreAndBackgroundJobsCannotOverlap()
    {
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        await service.CreateAsync(default);
        var backup = Assert.Single(await service.ListAsync(default));
        using (jobs.EnterJob())
        {
            var error = await Assert.ThrowsAsync<ApiException>(() => service.RestoreAsync(backup.Id, default));
            Assert.Equal(409, error.StatusCode);
        }
        using (jobs.EnterRestore())
        {
            var error = Assert.Throws<ApiException>(() => jobs.EnterJob());
            Assert.Equal(409, error.StatusCode);
        }
        await service.RestoreAsync(backup.Id, default);
    }

    [Fact]
    public async Task HealthCheckDoesNotWaitForSerializedDatabaseOperation()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = fixture.Database.ExecuteAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        });
        try
        {
            await entered.Task;
            Assert.True(await fixture.Database.HealthAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            release.SetResult();
            await operation;
        }
    }

    [Fact]
    public async Task OfflineRecoveryRestoresCorruptDatabaseAndPreservesOriginalBytes()
    {
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        var keys = new IntegrationKeyService(fixture.Database, TimeProvider.System);
        var created = await keys.CreateAsync("homeapp", true, false, default);
        var activity = await fixture.Activities.CreateAsync(new("Recovered", null));
        await service.CreateAsync(default);
        var backup = Assert.Single(await service.ListAsync(default));
        var backupPath = Path.Combine(fixture.Root, "backup.db");
        await File.WriteAllBytesAsync(backupPath, store.Items[backup.Id].Data);
        var databasePath = Path.Combine(fixture.Root, "data", "test.db");
        byte[] corrupt = [1, 2, 3];
        await File.WriteAllBytesAsync(databasePath, corrupt);

        var preserved = await OfflineDatabaseRecovery.RestoreAsync(backupPath, databasePath, "0.4.0", version, true);

        Assert.NotNull(preserved);
        Assert.Equal(corrupt, await File.ReadAllBytesAsync(preserved));
        Assert.Equal("Recovered", (await fixture.Activities.GetAsync(activity.Id)).Name);
        Assert.Null(await keys.VerifyAsync(created.Key, default));
        Assert.True(Assert.Single((await keys.ListAsync(1, 20, default)).Items).Revoked);
        Assert.True(await fixture.Database.HealthAsync());
    }

    [Fact]
    public async Task OfflineRecoveryRejectsInvalidInputWithoutReplacingDatabase()
    {
        var backupPath = Path.Combine(fixture.Root, "invalid.db");
        var databasePath = Path.Combine(fixture.Root, "data", "test.db");
        await File.WriteAllBytesAsync(backupPath, [1, 2, 3]);
        var original = await File.ReadAllBytesAsync(databasePath);
        await Assert.ThrowsAsync<InvalidOperationException>(() => OfflineDatabaseRecovery.RestoreAsync(backupPath, databasePath, "0.4.0", version, false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => OfflineDatabaseRecovery.RestoreAsync(backupPath, databasePath, "0.3.0", version, true));
        await Assert.ThrowsAsync<ApiException>(() => OfflineDatabaseRecovery.RestoreAsync(backupPath, databasePath, "0.4.0", version, true));
        await File.WriteAllBytesAsync(databasePath + "-journal", [4]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => OfflineDatabaseRecovery.RestoreAsync(backupPath, databasePath, "0.4.0", version, true));
        Assert.Equal(original, await File.ReadAllBytesAsync(databasePath));
    }

    [Fact]
    public async Task OfflineRecoveryRecreatesMissingDatabaseAndRejectsDifferentSchema()
    {
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        var activity = await fixture.Activities.CreateAsync(new("Recovered", null));
        await service.CreateAsync(default);
        var backup = Assert.Single(await service.ListAsync(default));
        var backupPath = Path.Combine(fixture.Root, "backup.db");
        await File.WriteAllBytesAsync(backupPath, store.Items[backup.Id].Data);
        var databasePath = Path.Combine(fixture.Root, "data", "test.db");
        await using (var candidate = new SqliteConnection($"Data Source={backupPath};Pooling=False"))
        {
            await candidate.OpenAsync();
            using var command = candidate.CreateCommand();
            command.CommandText = "CREATE TABLE UnexpectedTable (Id INTEGER PRIMARY KEY);";
            await command.ExecuteNonQueryAsync();
        }
        var original = await File.ReadAllBytesAsync(databasePath);
        await Assert.ThrowsAsync<ApiException>(() => OfflineDatabaseRecovery.RestoreAsync(backupPath, databasePath, "0.4.0", version, true));
        Assert.Equal(original, await File.ReadAllBytesAsync(databasePath));

        await File.WriteAllBytesAsync(backupPath, store.Items[backup.Id].Data);
        await using (var candidate = new SqliteConnection($"Data Source={backupPath};Pooling=False"))
        {
            await candidate.OpenAsync();
            using var command = candidate.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL;";
            Assert.Equal("wal", await command.ExecuteScalarAsync());
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => OfflineDatabaseRecovery.RestoreAsync(backupPath, databasePath, "0.4.0", version, true));
        Assert.Equal(original, await File.ReadAllBytesAsync(databasePath));

        await File.WriteAllBytesAsync(backupPath, store.Items[backup.Id].Data);
        File.Delete(databasePath);
        Assert.Null(await OfflineDatabaseRecovery.RestoreAsync(backupPath, databasePath, "0.4.0", version, true));
        Assert.Equal("Recovered", (await fixture.Activities.GetAsync(activity.Id)).Name);
    }

    [Fact]
    public async Task OfflineRecoveryCommandRequiresConfirmationAndRestoresWithoutStartingHost()
    {
        var applicationVersion = BackupApplicationVersion.FromReleaseManifest();
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, applicationVersion);
        var activity = await fixture.Activities.CreateAsync(new("Recovered", null));
        await service.CreateAsync(default);
        var backup = Assert.Single(await service.ListAsync(default));
        var backupVersion = Assert.IsType<string>(store.ApplicationVersions[backup.Id]);
        var backupPath = Path.Combine(fixture.Root, "backup.db");
        await File.WriteAllBytesAsync(backupPath, store.Items[backup.Id].Data);
        var databasePath = Path.Combine(fixture.Root, "data", "test.db");
        await File.WriteAllBytesAsync(databasePath, [1, 2, 3]);

        async Task<int> RunAsync(bool confirm)
        {
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(typeof(BackupApplicationVersion).Assembly.Location);
            start.ArgumentList.Add("offline-restore");
            start.ArgumentList.Add(backupPath);
            start.ArgumentList.Add(backupVersion);
            start.ArgumentList.Add(databasePath);
            if (confirm) start.ArgumentList.Add("--writers-stopped");
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync();
            return process.ExitCode;
        }

        Assert.NotEqual(0, await RunAsync(false));
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(databasePath));
        Assert.Equal(0, await RunAsync(true));
        Assert.Equal("Recovered", (await fixture.Activities.GetAsync(activity.Id)).Name);
    }

    [Fact]
    public async Task FailedUploadVerificationDoesNotExposeBackup()
    {
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        store.CorruptVerification = true;
        var error = await Assert.ThrowsAsync<ApiException>(() => service.CreateAsync(default));
        Assert.Equal(503, error.StatusCode);
        Assert.Empty(await service.ListAsync(default));
        var id = Assert.Single(store.Items).Key;
        var missing = await Assert.ThrowsAsync<ApiException>(() => service.RestoreAsync(id, default));
        Assert.Equal(404, missing.StatusCode);
        var deleteMissing = await Assert.ThrowsAsync<ApiException>(() => service.DeleteAsync(id, default));
        Assert.Equal(404, deleteMissing.StatusCode);
    }

    [Fact]
    public async Task RestoreDoesNotReplaceInvalidLiveDatabase()
    {
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        await service.CreateAsync(default);
        var backup = Assert.Single(await service.ListAsync(default));
        await using (var connection = await fixture.OpenAsync())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA foreign_keys=OFF; INSERT INTO MaintenanceEntries (ActivityId, MaintenanceDate) VALUES (999, '2026-12-12');";
            await command.ExecuteNonQueryAsync();
        }
        var error = await Assert.ThrowsAsync<ApiException>(() => service.RestoreAsync(backup.Id, default));
        Assert.Equal(422, error.StatusCode);
        Assert.Equal("The current database cannot be preserved for rollback.", error.Message);
        Assert.Single(await service.ListAsync(default));
        Assert.Single((await fixture.Entries.ListAsync(new())).Items);
    }

    [Theory]
    [InlineData("0.4.0", "0.4", true)]
    [InlineData("0.4.1", "0.4", true)]
    [InlineData("0.4.999", "0.4", true)]
    [InlineData("0.3.0", "0.3", false)]
    [InlineData("0.5.0", "0.5", false)]
    [InlineData("1.4.0", "1.4", false)]
    [InlineData(null, null, false)]
    [InlineData("invalid", null, false)]
    [InlineData("0.4", null, false)]
    [InlineData("0.4.1.0", null, false)]
    public async Task RestoreRequiresMatchingMajorMinorVersion(string? backupVersion, string? restoreSeries, bool compatible)
    {
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        var activity = await fixture.Activities.CreateAsync(new("Before", null));
        await service.CreateAsync(default);
        var backup = Assert.Single(await service.ListAsync(default));
        Assert.Equal("0.4.0", store.ApplicationVersions[backup.Id]);
        await fixture.Activities.UpdateAsync(activity.Id, new("After", null));
        store.ApplicationVersions[backup.Id] = backupVersion;
        var listed = Assert.Single(await service.ListAsync(default));
        Assert.Equal(restoreSeries, listed.RestoreSeries);
        Assert.Equal(compatible, listed.IsVersionCompatible);
        if (compatible)
        {
            await service.RestoreAsync(backup.Id, default);
            Assert.Equal("Before", (await fixture.Activities.GetAsync(activity.Id)).Name);
            var rollback = Assert.Single(await service.ListAsync(default), item => item.Kind == "rollback");
            Assert.Equal("0.4.0", store.ApplicationVersions[rollback.Id]);
        }
        else
        {
            var error = await Assert.ThrowsAsync<ApiException>(() => service.RestoreAsync(backup.Id, default));
            Assert.Equal(422, error.StatusCode);
            Assert.Equal("After", (await fixture.Activities.GetAsync(activity.Id)).Name);
            Assert.Single(await service.ListAsync(default));
        }
    }

    [Fact]
    public async Task OlderPatchBackupCanRestoreToNewerPatch()
    {
        var source = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        var activity = await fixture.Activities.CreateAsync(new("Before", null));
        await source.CreateAsync(default);
        var backup = Assert.Single(await source.ListAsync(default));
        await fixture.Activities.UpdateAsync(activity.Id, new("After", null));
        var target = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs,
            new BackupApplicationVersion(new Version(0, 4, 7)));

        await target.RestoreAsync(backup.Id, default);

        Assert.Equal("Before", (await fixture.Activities.GetAsync(activity.Id)).Name);
        var rollback = Assert.Single(await target.ListAsync(default), item => item.Kind == "rollback");
        Assert.Equal("0.4.7", store.ApplicationVersions[rollback.Id]);
    }

    [Fact]
    public async Task MatchingMinorVersionDoesNotBypassSchemaValidation()
    {
        var service = new DatabaseBackupService(fixture.Database, store, TimeProvider.System, jobs, version);
        var activity = await fixture.Activities.CreateAsync(new("Before", null));
        await service.CreateAsync(default);
        var backup = Assert.Single(await service.ListAsync(default));
        var path = Path.Combine(fixture.Root, "incompatible.db");
        await File.WriteAllBytesAsync(path, store.Items[backup.Id].Data);
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false
        }.ToString()))
        {
            await connection.OpenAsync();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE UnexpectedTable (Id INTEGER PRIMARY KEY);";
            await command.ExecuteNonQueryAsync();
        }
        store.Items[backup.Id] = ("manual", await File.ReadAllBytesAsync(path));
        store.ApplicationVersions[backup.Id] = "0.4.99";
        await fixture.Activities.UpdateAsync(activity.Id, new("After", null));

        var error = await Assert.ThrowsAsync<ApiException>(() => service.RestoreAsync(backup.Id, default));

        Assert.Equal(422, error.StatusCode);
        Assert.Equal("After", (await fixture.Activities.GetAsync(activity.Id)).Name);
        Assert.Single(await service.ListAsync(default));
    }

    public void Dispose() => fixture.Dispose();

    private sealed class FakeBackupStore : IDatabaseBackupStore
    {
        public Dictionary<string, (string Kind, byte[] Data)> Items { get; } = [];
        public Dictionary<string, string?> ApplicationVersions { get; } = [];
        public HashSet<string> Verified { get; } = [];
        public bool FailUploads { get; set; }
        public bool CorruptVerification { get; set; }

        public Task<IReadOnlyList<DatabaseBackup>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DatabaseBackup>>(Items.Where(item => Verified.Contains(item.Key)).Select(item =>
                new DatabaseBackup(item.Key, DateTimeOffset.UtcNow, item.Value.Data.Length, item.Value.Kind,
                    ApplicationVersions.GetValueOrDefault(item.Key))).ToArray());

        public async Task<string> UploadAsync(string id, string kind, string applicationVersion, Stream content, CancellationToken cancellationToken)
        {
            if (FailUploads) throw new IOException("Upload failed.");
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            Items.Add(id, (kind, buffer.ToArray()));
            ApplicationVersions.Add(id, applicationVersion);
            return "version";
        }

        public Task MarkVerifiedAsync(string id, string version, CancellationToken cancellationToken)
        {
            Verified.Add(id);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string id, CancellationToken cancellationToken)
        {
            if (!Verified.Remove(id) || !Items.Remove(id))
                throw new ApiException(404, ErrorCode.NOT_FOUND, "Backup not found.");
            ApplicationVersions.Remove(id);
            return Task.CompletedTask;
        }

        public async Task<string?> DownloadAsync(string id, Stream destination, string? version, CancellationToken cancellationToken)
        {
            if (!Items.TryGetValue(id, out var item) || (version is null && !Verified.Contains(id)))
                throw new ApiException(404, ErrorCode.NOT_FOUND, "Backup not found.");
            await destination.WriteAsync(version is not null && CorruptVerification ? [1, 2, 3] : item.Data, cancellationToken);
            return ApplicationVersions[id];
        }
    }
}