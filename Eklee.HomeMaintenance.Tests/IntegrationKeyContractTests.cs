using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Eklee.HomeMaintenance.Tests;

public sealed class IntegrationKeyContractTests
{
    private const string Endpoint = "/api/integration-keys";
    private const string ProxyEndpoint = Endpoint + "/proxy";

    [Fact]
    public async Task KeyManagementDeniesEvenApprovedMembers()
    {
        using var factory = new ApiFactory();
        using var admin = factory.AuthorizedClient();
        var user = Guid.NewGuid().ToString();
        Claim[] claims = [new("tid", ApiFactory.Tenant), new("oid", user), new("scp", ApiFactory.Scope)];
        using var member = factory.AuthorizedClient(factory.Token(claims));
        (await member.PostAsync("/api/access/requests", null)).EnsureSuccessStatusCode();
        var requests = await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests?status=Pending");
        (await admin.PostAsync($"/api/access/requests/{Assert.Single(requests!.Items).Id}/approve", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync("/api/activities")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(Endpoint)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync(Endpoint, new CreateIntegrationKeyRequest("homeapp", true, false))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"{Endpoint}/1/revoke", null)).StatusCode);
    }

    [Fact]
    public async Task CreateDisclosesOnceAndRevocationPreservesOnlyMetadata()
    {
        using var factory = new ApiFactory();
        using var admin = factory.AuthorizedClient();
        var noPermissions = new CreateIntegrationKeyRequest("homeapp", false, false);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Endpoint, noPermissions)).StatusCode);
        using var response = await admin.PostAsJsonAsync(Endpoint, noPermissions with { Name = " homeapp ", ReadActivities = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var created = (await response.Content.ReadFromJsonAsync<CreatedIntegrationKey>())!;
        Assert.Equal(64, created.Key.Length);
        Assert.Equal("homeapp", created.Metadata.Name);
        Assert.Equal(created.Key[..3], created.Metadata.Prefix);
        Assert.False(created.Metadata.Revoked);
        Assert.NotEqual(default, created.Metadata.CreatedAt);
        await using var connection = await factory.Storage.OpenAsync();
        using var command = SqliteDatabase.Command(connection, null, "SELECT KeyDigest FROM IntegrationKeys;");
        Assert.Equal(SHA256.HashData(Convert.FromHexString(created.Key)), Assert.IsType<byte[]>(await command.ExecuteScalarAsync()));

        using var integration = IntegrationClient(factory, created.Key);
        Assert.Equal(HttpStatusCode.OK, (await integration.GetAsync("/api/activities")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"{Endpoint}/{created.Metadata.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await integration.GetAsync("/api/activities")).StatusCode);
        using var listed = await admin.GetAsync(Endpoint);
        Assert.DoesNotContain(created.Key, await listed.Content.ReadAsStringAsync());
        var metadata = Assert.Single((await listed.Content.ReadFromJsonAsync<PagedResult<IntegrationKey>>())!.Items);
        Assert.Equal(created.Metadata with { Revoked = true }, metadata);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task OnlySelectedCollectionsAcceptTheKeyOverHttps(bool readActivities, bool readEntries)
    {
        using var factory = new ApiFactory();
        using var admin = factory.AuthorizedClient();
        using var response = await admin.PostAsJsonAsync(Endpoint, new CreateIntegrationKeyRequest("homeapp", readActivities, readEntries));
        var created = (await response.Content.ReadFromJsonAsync<CreatedIntegrationKey>())!;
        using var integration = IntegrationClient(factory, created.Key);
        Assert.Equal(readActivities ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await integration.GetAsync("/api/activities")).StatusCode);
        Assert.Equal(readEntries ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await integration.GetAsync("/api/maintenance-entries")).StatusCode);
        foreach (var route in new[] { "/api/activities/1", "/api/maintenance-entries/1", "/api/equipment", "/api/jobs/scheduler", Endpoint })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await integration.GetAsync(route)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await integration.PostAsync("/api/activities", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await integration.PostAsync($"{Endpoint}/{created.Metadata.Id}/revoke", null)).StatusCode);
        using var insecure = IntegrationClient(factory, created.Key, "http");
        insecure.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        Assert.Equal(HttpStatusCode.Unauthorized, (await insecure.GetAsync("/api/activities")).StatusCode);
        using var invalid = IntegrationClient(factory, new string('0', 64));
        Assert.Equal(HttpStatusCode.Unauthorized, (await invalid.GetAsync("/api/activities")).StatusCode);
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/activities")).StatusCode);
    }

    [Fact]
    public async Task ProxySettingsRouteIsNotAvailableToAdmin()
    {
        using var factory = new ApiFactory();
        using var admin = factory.AuthorizedClient();
        using var read = await admin.GetAsync(ProxyEndpoint);
        using var write = await admin.PutAsJsonAsync(ProxyEndpoint, new { });
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, write.StatusCode);
    }

    private static HttpClient IntegrationClient(ApiFactory factory, string key, string scheme = "https")
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"{scheme}://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("IntegrationKey", key);
        return client;
    }
}