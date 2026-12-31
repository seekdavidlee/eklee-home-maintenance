using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Http;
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
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(ProxyEndpoint)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync(ProxyEndpoint, new IntegrationProxySetting("172.30.0.2"))).StatusCode);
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

    [Theory]
    [InlineData("172.30.0.2", "172.30.0.2", "https", HttpStatusCode.OK)]
    [InlineData("172.30.0.2", "::ffff:172.30.0.2", "https", HttpStatusCode.OK)]
    [InlineData("172.30.0.2", "172.30.0.3", "https", HttpStatusCode.Unauthorized)]
    [InlineData("172.30.0.2", null, "https", HttpStatusCode.Unauthorized)]
    [InlineData("172.30.0.2", "172.30.0.2", null, HttpStatusCode.Unauthorized)]
    [InlineData("172.30.0.2", "172.30.0.2", "http", HttpStatusCode.Unauthorized)]
    [InlineData("172.30.0.2", "172.30.0.2", "http, https", HttpStatusCode.Unauthorized)]
    [InlineData("127.0.0.1", "127.0.0.1", "https", HttpStatusCode.Unauthorized)]
    [InlineData("invalid", "172.30.0.2", "https", HttpStatusCode.Unauthorized)]
    public async Task HttpIntegrationRequestsRequireTrustedProxyAndOriginalHttps(string proxy, string? peer,
        string? scheme, HttpStatusCode expected)
    {
        using var factory = new ApiFactory(overrides: new() { ["IntegrationKeys:TrustedProxyIp"] = proxy });
        using var admin = factory.AuthorizedClient();
        using var response = await admin.PostAsJsonAsync(Endpoint, new CreateIntegrationKeyRequest("homeapp", true, false));
        response.EnsureSuccessStatusCode();
        var created = (await response.Content.ReadFromJsonAsync<CreatedIntegrationKey>())!;

        Assert.Equal(expected, await SendProxiedAsync(factory, created.Key, peer, scheme));
    }

    [Fact]
    public async Task AdminCanChangeAndDisableProxyTrustImmediately()
    {
        const string original = "172.30.0.2";
        const string replacement = "172.30.0.3";
        const string additional = "172.30.0.4";
        using var factory = new ApiFactory(overrides: new() { ["IntegrationKeys:TrustedProxyIp"] = original });
        using var admin = factory.AuthorizedClient();
        using var issued = await admin.PostAsJsonAsync(Endpoint, new CreateIntegrationKeyRequest("homeapp", true, false));
        issued.EnsureSuccessStatusCode();
        var created = (await issued.Content.ReadFromJsonAsync<CreatedIntegrationKey>())!;
        Assert.Equal(new IntegrationProxySetting(original), await admin.GetFromJsonAsync<IntegrationProxySetting>(ProxyEndpoint));

        foreach (var invalid in new[] { "http://home-maintenance:8080", "172.30.0.0/24", "::ffff:127.0.0.1", "0.0.0.0",
            $"{replacement}, 127.0.0.1", string.Join(',', Enumerable.Repeat(replacement, 17)) })
        {
            using var rejected = await admin.PutAsJsonAsync(ProxyEndpoint, new IntegrationProxySetting(invalid));
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }

        using var missing = await admin.PutAsJsonAsync(ProxyEndpoint, new { });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await SendProxiedAsync(factory, created.Key, original));

        var allowed = new IntegrationProxySetting($"{replacement}, {additional}");
        using var updated = await admin.PutAsJsonAsync(ProxyEndpoint,
            new IntegrationProxySetting($"{replacement},{additional},::ffff:{replacement}"));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(allowed, await admin.GetFromJsonAsync<IntegrationProxySetting>(ProxyEndpoint));
        Assert.Equal(HttpStatusCode.Unauthorized, await SendProxiedAsync(factory, created.Key, original));
        Assert.Equal(HttpStatusCode.OK, await SendProxiedAsync(factory, created.Key, replacement));
        Assert.Equal(HttpStatusCode.OK, await SendProxiedAsync(factory, created.Key, additional));

        using var disabled = await admin.PutAsJsonAsync(ProxyEndpoint, new IntegrationProxySetting(null));
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Assert.Equal(new IntegrationProxySetting(null), await admin.GetFromJsonAsync<IntegrationProxySetting>(ProxyEndpoint));
        Assert.Equal(HttpStatusCode.Unauthorized, await SendProxiedAsync(factory, created.Key, replacement));
        Assert.Equal(HttpStatusCode.Unauthorized, await SendProxiedAsync(factory, created.Key, additional));
        Assert.Equal(HttpStatusCode.Unauthorized, await SendProxiedAsync(factory, created.Key, original));
    }

    private static async Task<HttpStatusCode> SendProxiedAsync(ApiFactory factory, string key, string? peer, string? scheme = "https")
    {
        var result = await factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = peer is null ? null : IPAddress.Parse(peer);
            context.Request.Host = new HostString("localhost");
            context.Request.Scheme = "http";
            context.Request.Method = HttpMethods.Get;
            context.Request.Path = "/api/activities";
            context.Request.Headers.Authorization = $"IntegrationKey {key}";
            context.Request.Headers["X-Forwarded-Proto"] = scheme;
        });

        return (HttpStatusCode)result.Response.StatusCode;
    }

    private static HttpClient IntegrationClient(ApiFactory factory, string key, string scheme = "https")
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"{scheme}://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("IntegrationKey", key);
        return client;
    }
}