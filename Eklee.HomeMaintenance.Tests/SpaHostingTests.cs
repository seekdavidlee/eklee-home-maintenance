using System.Net;
using System.Net.Http.Headers;
using Xunit;

namespace Eklee.HomeMaintenance.Tests;

public sealed class SpaHostingTests : IDisposable
{
    private const string Shell = "<!doctype html><title>Maintenance fixture</title>";
    private const string Asset = "export default 42;";
    private const string Config = "{\"VITE_API_BASE_URL\":\"/api\"}";
    private readonly DirectoryInfo webRoot = Directory.CreateTempSubdirectory();
    private readonly ApiFactory factory;

    public SpaHostingTests()
    {
        webRoot.CreateSubdirectory("assets");
        File.WriteAllText(Path.Combine(webRoot.FullName, "index.html"), Shell);
        File.WriteAllText(Path.Combine(webRoot.FullName, "assets", "app.js"), Asset);
        File.WriteAllText(Path.Combine(webRoot.FullName, "config.json"), Config);
        factory = new ApiFactory(webRoot: webRoot.FullName);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/equipment/detail")]
    [InlineData("/index.html")]
    public async Task AnonymousNavigationServesUncachedShell(string path)
    {
        using var client = CreateBrowserClient();
        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(Shell, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AnonymousAssetCanBeStoredAndRevalidated()
    {
        using var client = CreateBrowserClient();
        using var response = await client.GetAsync("/assets/app.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Asset, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.Public);
        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.False(response.Headers.CacheControl?.NoStore);
        var entityTag = Assert.IsType<EntityTagHeaderValue>(response.Headers.ETag);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/assets/app.js");
        request.Headers.IfNoneMatch.Add(entityTag);
        using var revalidated = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, revalidated.StatusCode);
        Assert.True(revalidated.Headers.CacheControl?.Public);
        Assert.True(revalidated.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task AnonymousRuntimeConfigIsNotStored()
    {
        using var client = CreateBrowserClient();
        using var response = await client.GetAsync("/config.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(Config, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/api/unknown")]
    [InlineData("/assets/missing.js")]
    [InlineData("/assets/missing")]
    public async Task UnknownApiAndAssetRoutesReturnUncachedJson(string path)
    {
        using var client = CreateBrowserClient();
        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("NOT_FOUND", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private HttpClient CreateBrowserClient()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        return client;
    }

    public void Dispose()
    {
        factory.Dispose();
        webRoot.Delete(recursive: true);
    }
}