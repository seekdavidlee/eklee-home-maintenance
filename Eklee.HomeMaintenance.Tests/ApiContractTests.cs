using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Eklee.HomeMaintenance.Tests;

public sealed class ApiContractTests
{
    internal static async Task AssertErrorAsync(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Single(json.RootElement.EnumerateObject());
        var error = json.RootElement.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));
        Assert.True(error.TryGetProperty("details", out _));
        foreach (var secret in new[] { "private-value", "SELECT ", "Data Source=", "test.db", "SqliteException", "System.", "login.microsoftonline" })
        {
            Assert.DoesNotContain(secret, body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("GET", "/api/activities")]
    [InlineData("POST", "/api/activities")]
    [InlineData("GET", "/api/activities/1")]
    [InlineData("PUT", "/api/activities/1")]
    [InlineData("POST", "/api/activities/1/archive")]
    [InlineData("GET", "/api/equipment")]
    [InlineData("POST", "/api/equipment")]
    [InlineData("GET", "/api/equipment/1")]
    [InlineData("PUT", "/api/equipment/1")]
    [InlineData("GET", "/api/maintenance-entries")]
    [InlineData("POST", "/api/maintenance-entries")]
    [InlineData("GET", "/api/maintenance-entries/1")]
    [InlineData("PUT", "/api/maintenance-entries/1")]
    [InlineData("DELETE", "/api/maintenance-entries/1")]
    public async Task EveryPrivateRouteDeniesAnonymousAccess(string method, string path)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request);
        await AssertErrorAsync(response, 401, "UNAUTHORIZED");
    }

    [Fact]
    public async Task ActivityAndEntryRoutesHonorCrudHistoryLocationAndArchiveContracts()
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);
        using var create = await client.PostAsJsonAsync("/api/activities", new ActivityRequest("  Activity  ", "description"));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var activity = (await create.Content.ReadFromJsonAsync<Activity>())!;
        Assert.Equal($"/api/activities/{activity.Id}", create.Headers.Location?.AbsolutePath);
        Assert.Equal(activity, await client.GetFromJsonAsync<Activity>(create.Headers.Location));
        Assert.Single((await client.GetFromJsonAsync<PagedResult<Activity>>("/api/activities"))!.Items);
        using var update = await client.PutAsJsonAsync($"/api/activities/{activity.Id}", new ActivityRequest("Changed", null));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Null((await update.Content.ReadFromJsonAsync<Activity>())!.Description);
        using var entryCreate = await client.PostAsJsonAsync("/api/maintenance-entries", new MaintenanceEntryRequest(activity.Id, "2026-11-08", "notes"));
        Assert.Equal(HttpStatusCode.Created, entryCreate.StatusCode);
        var entry = (await entryCreate.Content.ReadFromJsonAsync<MaintenanceEntry>())!;
        Assert.Equal($"/api/maintenance-entries/{entry.Id}", entryCreate.Headers.Location?.AbsolutePath);
        Assert.Contains("\"maintenanceDate\":\"2026-11-08\"", await entryCreate.Content.ReadAsStringAsync());
        Assert.Equal(entry, await client.GetFromJsonAsync<MaintenanceEntry>(entryCreate.Headers.Location));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/activities/{activity.Id}/archive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/activities/{activity.Id}/archive", null)).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<PagedResult<Activity>>("/api/activities"))!.Items);
        Assert.True(Assert.Single((await client.GetFromJsonAsync<PagedResult<Activity>>("/api/activities?includeArchived=true"))!.Items).IsArchived);
        Assert.Single((await client.GetFromJsonAsync<PagedResult<MaintenanceEntry>>(
            $"/api/maintenance-entries?activityId={activity.Id}&fromDate=2026-11-08&toDate=2026-11-08"))!.Items);
        using var entryUpdate = await client.PutAsJsonAsync($"/api/maintenance-entries/{entry.Id}",
            new MaintenanceEntryRequest(activity.Id, "2026-11-09", null));
        Assert.Equal(HttpStatusCode.OK, entryUpdate.StatusCode);
        Assert.Null((await entryUpdate.Content.ReadFromJsonAsync<MaintenanceEntry>())!.Notes);
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/maintenance-entries",
            new MaintenanceEntryRequest(activity.Id, "2026-11-09", null)), 409, "CONFLICT");
        using var deleted = await client.DeleteAsync($"/api/maintenance-entries/{entry.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal("", await deleted.Content.ReadAsStringAsync());
        await AssertErrorAsync(await client.GetAsync($"/api/maintenance-entries/{entry.Id}"), 404, "NOT_FOUND");
    }

    [Theory]
    [InlineData("/api/activities/private-value")]
    [InlineData("/api/activities/0")]
    [InlineData("/api/activities?page=private-value")]
    [InlineData("/api/activities?page=0")]
    [InlineData("/api/activities?page=2147483647&pageSize=100")]
    [InlineData("/api/activities?includeArchived=private-value")]
    [InlineData("/api/maintenance-entries/-1")]
    [InlineData("/api/maintenance-entries?activityId=private-value")]
    [InlineData("/api/maintenance-entries?activityId=0")]
    [InlineData("/api/maintenance-entries?fromDate=private-value")]
    [InlineData("/api/maintenance-entries?fromDate=2026-01-02&toDate=2026-01-01")]
    public async Task MalformedQueryAndPathInputsReturnSanitizedBadRequest(string path)
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient();
        await AssertErrorAsync(await client.GetAsync(path), 400, "BAD_REQUEST");
    }

    [Fact]
    public async Task EquipmentRoundTripsAndCanBeLinkedAndUnlinked()
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient();
        var request = new EquipmentRequest("  Furnace  ", "SN-123", "Manufacturer", "2028-01-01",
            new string('w', 150), "2026-01-01", new string('n', 300));
        using var created = await client.PostAsJsonAsync("/api/equipment", request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var equipment = (await created.Content.ReadFromJsonAsync<Equipment>())!;
        Assert.Equal(new Equipment(equipment.Id, "Furnace", request.SerialNumber, request.ManufacturerName,
            request.WarrantyDate, request.WarrantyDetails, request.PurchaseDate, request.Notes), equipment);
        Assert.Equal(equipment, await client.GetFromJsonAsync<Equipment>(created.Headers.Location));
        Assert.Equal(equipment, Assert.Single((await client.GetFromJsonAsync<PagedResult<Equipment>>("/api/equipment?pageSize=1"))!.Items));

        using var activityCreated = await client.PostAsJsonAsync("/api/activities", new ActivityRequest("Replace filter", null, EquipmentId: equipment.Id));
        Assert.Equal(HttpStatusCode.Created, activityCreated.StatusCode);
        var activity = Assert.Single((await client.GetFromJsonAsync<PagedResult<Activity>>("/api/activities"))!.Items);
        Assert.Equal(equipment.Id, activity.EquipmentId);
        Assert.Equal(equipment.Name, activity.EquipmentName);
        using var updated = await client.PutAsJsonAsync(created.Headers.Location, request with { Name = "Updated furnace" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("Updated furnace", (await client.GetFromJsonAsync<Activity>(activityCreated.Headers.Location))!.EquipmentName);
        using var unlinked = await client.PutAsJsonAsync(activityCreated.Headers.Location, new ActivityRequest(activity.Name, null));
        Assert.Equal(HttpStatusCode.OK, unlinked.StatusCode);
        Assert.Null((await unlinked.Content.ReadFromJsonAsync<Activity>())!.EquipmentId);
        Assert.Equal(equipment with { Name = "Updated furnace" }, await client.GetFromJsonAsync<Equipment>(created.Headers.Location));
    }

    [Fact]
    public async Task EquipmentAcceptsNameOnlyAndRejectsInvalidOptionalDetailsAndReferences()
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient();
        using var created = await client.PostAsJsonAsync("/api/equipment", new { name = "Furnace" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Null((await created.Content.ReadFromJsonAsync<Equipment>())!.WarrantyDate);
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/equipment", new { name = "   " }), 422, "VALIDATION_ERROR");
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/equipment", new { name = "Furnace", notes = new string('n', 301) }), 422, "VALIDATION_ERROR");
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/equipment", new { name = "Furnace", warrantyDetails = new string('w', 151) }), 422, "VALIDATION_ERROR");
        await AssertErrorAsync(await client.PutAsJsonAsync(created.Headers.Location, new { name = "Furnace", warrantyDetails = new string('w', 151) }), 422, "VALIDATION_ERROR");
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/equipment", new { name = "Furnace", purchaseDate = "2026-02-29" }), 422, "VALIDATION_ERROR");
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/activities", new ActivityRequest("Replace filter", null, EquipmentId: long.MaxValue)), 422, "VALIDATION_ERROR");
    }

    [Theory]
    [InlineData("{", 400)]
    [InlineData("null", 400)]
    [InlineData("{\"name\":12345}", 400)]
    [InlineData("{\"name\":\" \"}", 422)]
    [InlineData("{}", 422)]
    public async Task MalformedAndSemanticBodyErrorsHaveDistinctStatuses(string body, int status)
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient();
        using var response = await client.PostAsync("/api/activities", new StringContent(body, Encoding.UTF8, "application/json"));
        await AssertErrorAsync(response, status, status == 400 ? "BAD_REQUEST" : "VALIDATION_ERROR");
    }

    [Fact]
    public async Task EntrySemanticAndReferenceErrorsAreDistinct()
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient();
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/maintenance-entries", new MaintenanceEntryRequest(0, "2026-01-01", null)), 422, "VALIDATION_ERROR");
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/maintenance-entries", new MaintenanceEntryRequest(1, "2025-02-29", null)), 422, "VALIDATION_ERROR");
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/maintenance-entries", new MaintenanceEntryRequest(long.MaxValue, "2026-01-01", null)), 404, "NOT_FOUND");
    }

    [Fact]
    public async Task UnsupportedContentTypeAndMissingRouteUseTheEnvelope()
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient();
        await AssertErrorAsync(await client.PostAsync("/api/activities", new StringContent("private-value")), 400, "BAD_REQUEST");
        await AssertErrorAsync(await client.GetAsync("/api/no-such-route"), 404, "NOT_FOUND");
        await AssertErrorAsync(await client.GetAsync("/api/activities/9999"), 404, "NOT_FOUND");
    }

    [Fact]
    public async Task HealthIsAnonymousAndUsableWithoutEntraConfiguration()
    {
        using var factory = new ApiFactory(configured: false);
        using var client = factory.CreateClient();
        using var health = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        using var json = JsonDocument.Parse(await health.Content.ReadAsStringAsync());
        Assert.Equal("healthy", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("healthy", json.RootElement.GetProperty("services").GetProperty("sqlite").GetString());
        await AssertErrorAsync(await client.GetAsync("/api/activities"), 401, "UNAUTHORIZED");
    }

    [Fact]
    public async Task DatabaseFailuresReturnSanitized503ForHealthAndPrivateData()
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient();
        await using var connection = await factory.Storage.OpenAsync();
        using var drop = connection.CreateCommand();
        drop.CommandText = "DROP TABLE MaintenanceEntries; DROP TABLE Activities;";
        await drop.ExecuteNonQueryAsync();
        await AssertErrorAsync(await client.GetAsync("/api/health"), 503, "SERVICE_UNAVAILABLE");
        await AssertErrorAsync(await client.GetAsync("/api/activities"), 503, "SERVICE_UNAVAILABLE");
    }

    [Fact]
    public void InvalidDatabaseConfigurationPreventsStartup()
    {
        using var factory = new ApiFactory(overrides: new() { ["ConnectionStrings:HomeMaintenance"] = "invalid-setting=private-value" });
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public async Task StartupInitializesFreshDatabaseBeforeRequests()
    {
        using var factory = new ApiFactory();
        File.Delete(Path.Combine(factory.Storage.Root, "data", "test.db"));
        using var client = factory.CreateClient();
        await using var connection = await factory.Storage.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT MAX(Version) FROM SchemaMigrations;";
        Assert.Equal("20261230233531", await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task LockedDatabaseReturnsSanitized503WithoutClaimingSuccess()
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient();
        await using var connection = await factory.Storage.OpenAsync();
        using var transaction = connection.BeginTransaction(deferred: false);
        await AssertErrorAsync(await client.PostAsJsonAsync("/api/activities", new ActivityRequest("Activity", null)), 503, "SERVICE_UNAVAILABLE");
        transaction.Rollback();
        Assert.Empty((await client.GetFromJsonAsync<PagedResult<Activity>>("/api/activities"))!.Items);
    }

    [Fact]
    public async Task UnexpectedExceptionsNeverExposeInternalText()
    {
        using var factory = new ApiFactory(customize: services =>
        {
            services.RemoveAll<IActivityService>();
            services.AddScoped<IActivityService>(_ => throw new InvalidOperationException("private-value SELECT password FROM secrets test.db"));
        });
        using var client = factory.AuthorizedClient();
        await AssertErrorAsync(await client.GetAsync("/api/activities"), 500, "INTERNAL_ERROR");
    }

    [Fact]
    public async Task DevelopmentOpenApiContainsAccessMaintenanceJobsMigrationAndBackupOperations()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var methods = new[] { "get", "post", "put", "delete" };
        var paths = json.RootElement.GetProperty("paths");
        var count = paths.EnumerateObject()
            .Sum(path => path.Value.EnumerateObject().Count(operation => methods.Contains(operation.Name)));
        Assert.Equal(49, count);
        var integrationKeys = paths.GetProperty("/api/integration-keys");
        Assert.True(integrationKeys.TryGetProperty("get", out _));
        Assert.True(integrationKeys.TryGetProperty("post", out _));
        var integrationProxy = paths.GetProperty("/api/integration-keys/proxy");
        Assert.True(integrationProxy.TryGetProperty("get", out _));
        Assert.True(integrationProxy.TryGetProperty("put", out _));
        Assert.True(paths.GetProperty("/api/integration-keys/{id}/revoke").TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty("/api/access/requests/{id}/approve", out _));
        Assert.True(paths.TryGetProperty("/api/access/requests/{id}/decline", out _));
        Assert.True(paths.TryGetProperty("/api/access/requests/{id}/revoke", out _));
        Assert.True(paths.GetProperty("/api/database/migrations").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/database/migrations/{version}/rollback").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/database/migrations/{version}/push").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/database/backups").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/database/backups").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/database/backups/{id}").TryGetProperty("delete", out _));
        Assert.True(paths.GetProperty("/api/database/backups/{id}/restore").TryGetProperty("post", out _));
        var sasPath = paths.GetProperty("/api/database/backups/sas");
        Assert.True(sasPath.TryGetProperty("get", out _));
        Assert.True(sasPath.TryGetProperty("put", out _));
        Assert.True(sasPath.TryGetProperty("delete", out _));
        Assert.True(paths.TryGetProperty("/api/activities/{activityId}/reminders/{id}", out _));
        Assert.True(paths.TryGetProperty("/api/reminders/smtp", out _));
        Assert.True(paths.TryGetProperty("/api/jobs/executions", out _));
        Assert.True(paths.TryGetProperty("/api/jobs/trigger", out _));
        Assert.True(paths.TryGetProperty("/api/jobs/scheduled", out _));
        var schedulerPath = paths.GetProperty("/api/jobs/scheduler");
        Assert.True(schedulerPath.TryGetProperty("get", out _));
        Assert.True(schedulerPath.TryGetProperty("put", out _));
    }

    [Fact]
    public async Task ProductionDoesNotExposeOpenApi()
    {
        using var factory = new ApiFactory(environment: "Production");
        using var client = factory.AuthorizedClient();
        await AssertErrorAsync(await client.GetAsync("/openapi/v1.json"), 404, "NOT_FOUND");
    }
}