using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Xml.Linq;
using Azure.Core.Pipeline;
using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace Eklee.HomeMaintenance.Tests;

public sealed class BackupSasTests
{
    private const string Endpoint = "https://account.blob.core.windows.net/backups";
    private const string Signature = "sv=2024-11-04&sr=c&sp=rwl&se=2030-01-01T00:00:00Z&sig=fixture%3D";
    private const string SettingsRoute = "/api/database/backups/sas";
    private const string BackupsRoute = "/api/database/backups";
    private static readonly DateTimeOffset Now = new(2029, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("BlobEndpoint=" + Endpoint + ";SharedAccessSignature=?" + Signature)]
    [InlineData(Endpoint + "?" + Signature)]
    public void Parses_container_sas_without_attaching_query_to_destination(string input)
    {
        var target = BackupSasTarget.Parse(input, Now);

        Assert.Equal(Endpoint, target.Container.AbsoluteUri);
        Assert.Equal(Signature, target.Signature);
    }

    [Theory]
    [InlineData("https://account.blob.core.windows.net.evil.example/backups")]
    [InlineData("https://account.blob.core.windows.net/backups?query=value")]
    [InlineData("http://account.blob.core.windows.net/backups")]
    [InlineData("https://account.blob.core.windows.net/backups/extra")]
    public void Rejects_unapproved_endpoints(string endpoint)
    {
        var error = Assert.Throws<ApiException>(() => BackupSasTarget.Parse($"BlobEndpoint={endpoint};SharedAccessSignature={Signature}", Now));

        Assert.DoesNotContain("fixture", error.Message);
    }

    [Theory]
    [InlineData("sr=c", "sr=b", "scoped to the container")]
    [InlineData("sr=c&", "", "scoped to the container")]
    [InlineData("sp=rwl", "sp=rl", "Read, Write, and List")]
    [InlineData("2030-01-01", "2028-01-01", "expired")]
    public void Rejects_unusable_tokens_without_exposing_signature(string original, string replacement, string message)
    {
        var token = Signature.Replace(original, replacement, StringComparison.Ordinal);
        var error = Assert.Throws<ApiException>(() => BackupSasTarget.Parse($"BlobEndpoint={Endpoint};SharedAccessSignature={token}", Now));

        Assert.Contains(message, error.Message);
        Assert.DoesNotContain("fixture", error.Message);
    }

    [Fact]
    public async Task Admin_sas_survives_restart_and_creates_lists_and_restores_without_identity()
    {
        using var storage = new SqliteFixture();
        using var handler = new BlobTransport();
        using var http = new HttpClient(handler);
        var sidecar = Path.Combine(storage.Root, "data", "test.db.backup-sas");
        var keyPath = sidecar + ".key";
        var overrides = new Dictionary<string, string?>
        {
            ["ConnectionStrings:HomeMaintenance"] = storage.ConnectionString,
            ["Backups:ContainerUri"] = "https://fallback.blob.core.windows.net/backups",
            ["Backups:ManagedIdentityClientId"] = null
        };
        ApiFactory Start() => new(environment: "Production", overrides: overrides,
            customize: services => services.AddSingleton<HttpPipelineTransport>(new HttpClientTransport(http)));

        var connectionString = $"BlobEndpoint={Endpoint};SharedAccessSignature={Signature.Replace("2030-01-01", "2099-01-01", StringComparison.Ordinal)}";
        var request = new { connectionString };
        using (var factory = Start())
        {
            using var anonymous = factory.CreateClient();
            using var admin = factory.AuthorizedClient();
            using var member = factory.AuthorizedClient(factory.Token([new("tid", ApiFactory.Tenant),
                new("oid", Guid.NewGuid().ToString()), new("scp", ApiFactory.Scope)]));
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(SettingsRoute)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(SettingsRoute, request)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync(SettingsRoute)).StatusCode);
            await member.PostAsync("/api/access/requests", null);
            var access = Assert.Single((await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests"))!.Items);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/access/requests/{access.Id}/approve", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(SettingsRoute)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync(SettingsRoute, request)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.DeleteAsync(SettingsRoute)).StatusCode);
            Assert.Empty(handler.Requests);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync(BackupsRoute)).StatusCode);
            Assert.False(File.Exists(keyPath));

            using var saved = await admin.PutAsJsonAsync(SettingsRoute, request);
            var status = await saved.Content.ReadAsStringAsync();
            Assert.True(saved.IsSuccessStatusCode, $"{status}; probe calls: {string.Join(", ", handler.Requests)}; invalid requests: {handler.InvalidRequests}");
            Assert.Contains(Endpoint, status);
            Assert.DoesNotContain("fixture", status);
            Assert.Contains((HttpMethod.Put, "block"), handler.Requests);

            Assert.Equal(32, new FileInfo(keyPath).Length);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(keyPath));
            }
            var original = await File.ReadAllBytesAsync(sidecar);
            Assert.DoesNotContain("fixture", Encoding.Latin1.GetString(original));
            Assert.DoesNotContain(Endpoint, Encoding.Latin1.GetString(original));

            handler.RejectWrites = true;
            using var rejected = await admin.PutAsJsonAsync(SettingsRoute, new { connectionString = connectionString.Replace("account", "replacement", StringComparison.Ordinal) });
            var failure = await rejected.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
            Assert.Contains("Read, Write, and List", failure);
            Assert.DoesNotContain("fixture", failure);
            Assert.Equal(original, await File.ReadAllBytesAsync(sidecar));
            handler.RejectWrites = false;
        }

        using var restarted = Start();
        using var client = restarted.AuthorizedClient();
        Assert.Equal(new BackupSasStatus(true, Endpoint, false), await client.GetFromJsonAsync<BackupSasStatus>(SettingsRoute));
        var activity = await storage.Activities.CreateAsync(new("Before", null));
        using var created = await client.PostAsync(BackupsRoute, null);
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        var backup = Assert.Single((await client.GetFromJsonAsync<DatabaseBackupSummary[]>(BackupsRoute))!);
        Assert.DoesNotContain("fixture", Encoding.Latin1.GetString(handler.Blobs[backup.Id].Content));
        await storage.Activities.UpdateAsync(activity.Id, new("After", null));

        using var restored = await client.PostAsync($"{BackupsRoute}/{backup.Id}/restore", null);
        Assert.True(restored.IsSuccessStatusCode, await restored.Content.ReadAsStringAsync());
        Assert.Equal("Before", (await storage.Activities.GetAsync(activity.Id)).Name);
        Assert.Contains((await client.GetFromJsonAsync<DatabaseBackupSummary[]>(BackupsRoute))!, item => item.Kind == "rollback");
        Assert.DoesNotContain(handler.Requests, request => request.Method == HttpMethod.Delete);

        handler.RejectReads = true;
        using var unavailable = await client.GetAsync(BackupsRoute);
        var error = await unavailable.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Contains("configured SAS backup destination", error);
        Assert.DoesNotContain("fixture", error);

        var requestsBeforeKeyLoss = handler.Requests.Count;
        File.Delete(keyPath);
        Assert.Equal(new BackupSasStatus(true, null, false), await client.GetFromJsonAsync<BackupSasStatus>(SettingsRoute));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(BackupsRoute)).StatusCode);
        Assert.Equal(requestsBeforeKeyLoss, handler.Requests.Count);
        Assert.False(File.Exists(keyPath));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(SettingsRoute)).StatusCode);
        Assert.Equal(new BackupSasStatus(false, null, true), await client.GetFromJsonAsync<BackupSasStatus>(SettingsRoute));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(BackupsRoute)).StatusCode);
    }

    private sealed class BlobTransport : HttpMessageHandler
    {
        public sealed record Blob(byte[] Content, Dictionary<string, string> Metadata);
        public Dictionary<string, Blob> Blobs { get; } = [];
        public List<(HttpMethod Method, string Component)> Requests { get; } = [];
        public bool RejectWrites { get; set; }
        public bool RejectReads { get; set; }
        public int InvalidRequests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!;
            var query = QueryHelpers.ParseQuery(url.Query);
            var component = query.GetValueOrDefault("comp").ToString();
            Requests.Add((request.Method, component));
            var expectedHost = RejectWrites ? "replacement.blob.core.windows.net" : "account.blob.core.windows.net";
            if (query.GetValueOrDefault("sig") != "fixture=" || url.Host != expectedHost || url.Segments[1].TrimEnd('/') != "backups" ||
                request.Headers.Contains("Authorization"))
            {
                InvalidRequests++;
                return Failure(HttpStatusCode.BadRequest, "InvalidRequest");
            }

            if ((RejectWrites && request.Method == HttpMethod.Put) || RejectReads)
            {
                return Failure(HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch");
            }

            if (component == "list")
            {
                var blobs = new XElement("Blobs", Blobs.Select(pair => new XElement("Blob", new XElement("Name", pair.Key),
                    new XElement("Properties", new XElement("Creation-Time", Now.ToString("R")), new XElement("Last-Modified", Now.ToString("R")),
                        new XElement("Etag", "fixture-etag"), new XElement("BlobType", "BlockBlob"), new XElement("Content-Length", pair.Value.Content.Length)),
                    new XElement("Metadata", pair.Value.Metadata.Select(metadata => new XElement(metadata.Key, metadata.Value))))));
                var list = new XElement("EnumerationResults", new XAttribute("ServiceEndpoint", $"https://{url.Host}/"),
                    new XAttribute("ContainerName", "backups"), new XElement("MaxResults", query.GetValueOrDefault("maxresults").ToString()), blobs, new XElement("NextMarker"));
                return new(HttpStatusCode.OK) { Content = new StringContent(list.ToString(), Encoding.UTF8, "application/xml") };
            }

            var id = url.Segments[2];
            if (component == "block") return Success(HttpStatusCode.Created);
            if (request.Method == HttpMethod.Put)
            {
                var metadata = request.Headers.Where(header => header.Key.StartsWith("x-ms-meta-", StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(header => header.Key[10..].ToLowerInvariant(), header => header.Value.Single());
                Blobs[id] = new(component == "metadata" ? Blobs[id].Content : await request.Content!.ReadAsByteArrayAsync(cancellationToken), metadata);
                return Success(component == "metadata" ? HttpStatusCode.OK : HttpStatusCode.Created);
            }

            if (!Blobs.TryGetValue(id, out var blob)) return Failure(HttpStatusCode.NotFound, "BlobNotFound");
            Assert.True(request.Method == HttpMethod.Head || request.Method == HttpMethod.Get);
            var response = Success(HttpStatusCode.OK);
            response.Content = new ByteArrayContent(request.Method == HttpMethod.Get ? blob.Content : []);
            response.Content.Headers.ContentLength = blob.Content.Length;
            foreach (var (key, value) in blob.Metadata) response.Headers.Add($"x-ms-meta-{key}", value);
            return response;
        }

        private static HttpResponseMessage Success(HttpStatusCode status)
        {
            var response = new HttpResponseMessage(status);
            response.Headers.ETag = new("\"fixture-etag\"");
            response.Content.Headers.LastModified = Now;
            return response;
        }

        private static HttpResponseMessage Failure(HttpStatusCode status, string code)
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent($"<Error><Code>{code}</Code><Message>fixture</Message></Error>") };
            response.Headers.Add("x-ms-error-code", code);
            return response;
        }
    }
}