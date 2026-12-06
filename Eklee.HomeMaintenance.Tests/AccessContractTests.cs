using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Tests;

public sealed class AccessContractTests
{
    private static Claim[] ClaimsFor(string user, string? address = null) =>
        [new("tid", ApiFactory.Tenant), new("oid", user), new("scp", ApiFactory.Scope),
            .. address is null ? Array.Empty<Claim>() : new[] { new Claim("email", address) }];

    [Theory]
    [InlineData(null, false)]
    [InlineData("invalid", false)]
    [InlineData("true", true)]
    public async Task MigrationManagementRequiresTheDevFlagAndAdminAccess(string? value, bool enabled)
    {
        const string endpoint = "/api/database/migrations";
        using var factory = new ApiFactory(environment: "Production",
            overrides: new() { ["DEV_MODE"] = value });
        using var admin = factory.AuthorizedClient();
        using var anonymous = factory.CreateClient();
        using var other = factory.AuthorizedClient(factory.Token(ClaimsFor(Guid.NewGuid().ToString())));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(endpoint)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(endpoint)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsync($"{endpoint}/20261206130611/rollback", null)).StatusCode);
        Assert.Equal(new AccessStatus("Admin", null, enabled), await admin.GetFromJsonAsync<AccessStatus>("/api/access/me"));
        if (!enabled)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(endpoint)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"{endpoint}/20261206130611/rollback", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"{endpoint}/20261206130611/push", null)).StatusCode);
            return;
        }

        var status = (await admin.GetFromJsonAsync<MigrationStatus>(endpoint))!;
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"{endpoint}/20261203000000/rollback", null)).StatusCode);
        foreach (var version in status.Applied.Reverse())
        {
            using var rollback = await admin.PostAsync($"{endpoint}/{version}/rollback", null);
            rollback.EnsureSuccessStatusCode();
        }
        Assert.Empty((await admin.GetFromJsonAsync<MigrationStatus>(endpoint))!.Applied);
        Assert.Equal(new AccessStatus("Admin", null, true), await admin.GetFromJsonAsync<AccessStatus>("/api/access/me"));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/health")).StatusCode);
        foreach (var version in status.Applied)
        {
            using var push = await admin.PostAsync($"{endpoint}/{version}/push", null);
            push.EnsureSuccessStatusCode();
        }
        Assert.Equal(status.Applied, (await admin.GetFromJsonAsync<MigrationStatus>(endpoint))!.Applied);
    }

    [Fact]
    public async Task AdminCanDeclineReconsiderAndRevokeWithoutReissuingUserToken()
    {
        using var factory = new ApiFactory();
        var user = Guid.NewGuid().ToString();
        using var client = factory.AuthorizedClient(factory.Token(ClaimsFor(user)));
        using var admin = factory.AuthorizedClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/activities")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/access/requests")).StatusCode);
        Assert.Equal(new AccessStatus("None", null), await client.GetFromJsonAsync<AccessStatus>("/api/access/me"));
        Assert.Empty((await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests?status=Pending"))!.Items);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/activities", new { name = "Denied" })).StatusCode);
        Assert.Equal(new AccessStatus("None", "Pending"), await (await client.PostAsync("/api/access/requests", null)).Content.ReadFromJsonAsync<AccessStatus>());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/access/requests", null)).StatusCode);
        var pending = await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests?status=Pending");
        var request = Assert.Single(pending!.Items);
        Assert.Equal(user, request.ObjectId);
        Assert.Null(request.DisplayAddress);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/access/requests/{request.Id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/access/requests/{request.Id}/decline", null)).StatusCode);
        Assert.Equal(new AccessStatus("None", "Declined"), await client.GetFromJsonAsync<AccessStatus>("/api/access/me"));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/access/requests", null)).StatusCode);
        var declined = await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests?status=Declined");
        Assert.Equal(request.Id, Assert.Single(declined!.Items).Id);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/access/requests/{request.Id}/approve", null)).StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests?status=Declined"))!.Items);
        Assert.Equal(new AccessStatus("Member", "Approved"), await client.GetFromJsonAsync<AccessStatus>("/api/access/me"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/activities")).StatusCode);
        using var createdActivity = await client.PostAsJsonAsync("/api/activities", new { name = "Allowed" });
        Assert.Equal(HttpStatusCode.Created, createdActivity.StatusCode);
        var activity = (await createdActivity.Content.ReadFromJsonAsync<Activity>())!;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/activities/{activity.Id}", new { name = "Updated" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/equipment")).StatusCode);
        using var createdEquipment = await client.PostAsJsonAsync("/api/equipment", new { name = "Equipment" });
        Assert.Equal(HttpStatusCode.Created, createdEquipment.StatusCode);
        var equipment = (await createdEquipment.Content.ReadFromJsonAsync<Equipment>())!;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/equipment/{equipment.Id}", new { name = "Updated equipment" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/maintenance-entries")).StatusCode);
        using var createdEntry = await client.PostAsJsonAsync("/api/maintenance-entries", new { activityId = activity.Id, maintenanceDate = "2026-12-04" });
        Assert.Equal(HttpStatusCode.Created, createdEntry.StatusCode);
        var entry = (await createdEntry.Content.ReadFromJsonAsync<MaintenanceEntry>())!;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/maintenance-entries/{entry.Id}", new { activityId = activity.Id, maintenanceDate = "2026-12-05" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/access/requests/{request.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/activities")).StatusCode);
        Assert.Equal(new AccessStatus("None", "Revoked"), await client.GetFromJsonAsync<AccessStatus>("/api/access/me"));
        Assert.Equal(new AccessStatus("Admin", null), await admin.GetFromJsonAsync<AccessStatus>("/api/access/me"));
    }

    [Fact]
    public async Task DisplayAddressNeverTransfersAccessBetweenIdentities()
    {
        using var factory = new ApiFactory();
        var first = Guid.NewGuid().ToString();
        var second = Guid.NewGuid().ToString();
        using var client = factory.AuthorizedClient(factory.Token(ClaimsFor(first, "same@example.test")));
        using var other = factory.AuthorizedClient(factory.Token(ClaimsFor(second, "same@example.test")));
        using var admin = factory.AuthorizedClient();
        await client.PostAsync("/api/access/requests", null);
        var request = Assert.Single((await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests?status=Pending"))!.Items);
        await admin.PostAsync($"/api/access/requests/{request.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/activities")).StatusCode);
        Assert.Equal(new AccessStatus("None", null), await other.GetFromJsonAsync<AccessStatus>("/api/access/me"));
        using var changed = factory.AuthorizedClient(factory.Token(ClaimsFor(first, "different@example.test")));
        Assert.Equal(HttpStatusCode.OK, (await changed.GetAsync("/api/activities")).StatusCode);
    }

    [Theory]
    [InlineData("tid")]
    [InlineData("oid")]
    [InlineData("scp")]
    public async Task AccessEndpointsRejectMissingDelegatedClaims(string missing)
    {
        using var factory = new ApiFactory();
        using var client = factory.AuthorizedClient(factory.Token(ApiFactory.ValidClaims().Where(claim => claim.Type != missing)));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/access/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/access/requests", null)).StatusCode);
    }

    [Fact]
    public async Task AccessEndpointsRejectInvalidTokenAndDifferentTenant()
    {
        using var factory = new ApiFactory();
        using var invalid = factory.AuthorizedClient("not-a-jwt");
        Assert.Equal(HttpStatusCode.Unauthorized, (await invalid.PostAsync("/api/access/requests", null)).StatusCode);
        var claims = ClaimsFor(Guid.NewGuid().ToString()).Where(claim => claim.Type != "tid")
            .Append(new Claim("tid", Guid.NewGuid().ToString()));
        using var otherTenant = factory.AuthorizedClient(factory.Token(claims));
        Assert.Equal(HttpStatusCode.Forbidden, (await otherTenant.PostAsync("/api/access/requests", null)).StatusCode);
    }
}