using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Eklee.HomeMaintenance.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Eklee.HomeMaintenance.Tests;

public sealed class ApiFactory(bool configured = true, string environment = "Development",
    Action<IServiceCollection>? customize = null, Dictionary<string, string?>? overrides = null, string? webRoot = null)
    : WebApplicationFactory<Program>
{
    public const string Tenant = "9cb814c5-a708-4e44-8563-4dba1382a7d2";
    public const string User = "bfbe0535-b7fc-4e97-94c0-2c6cb9f69cc9";
    public const string Audience = "api://home-maintenance-test";
    public const string Scope = "maintenance.access";
    public const string Issuer = "https://login.microsoftonline.com/" + Tenant + "/v2.0";
    private readonly RSA rsa = RSA.Create(2048);
    public SqliteFixture Storage { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:HomeMaintenance"] = Storage.ConnectionString,
            ["Entra:TenantId"] = configured ? Tenant : "",
            ["Entra:AllowedUserObjectId"] = configured ? User : "",
            ["Entra:Audience"] = configured ? Audience : "",
            ["Entra:RequiredScope"] = configured ? Scope : "",
            ["AllowedHosts"] = "localhost",
            ["Logging:LogLevel:Default"] = "None"
        };
        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                settings[key] = value;
            }
        }
        builder.UseEnvironment(environment);
        if (webRoot is not null)
        {
            builder.UseWebRoot(webRoot);
        }
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(settings));
        builder.ConfigureServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                var oidc = new OpenIdConnectConfiguration { Issuer = Issuer };
                oidc.SigningKeys.Add(new RsaSecurityKey(rsa) { KeyId = "test-key" });
                options.Authority = null;
                options.MetadataAddress = "";
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(oidc);
                options.TokenValidationParameters.ValidIssuer = Issuer;
                options.TokenValidationParameters.ValidAudience = Audience;
            });
            customize?.Invoke(services);
        });
    }

    public static Claim[] ValidClaims() =>
        [new("tid", Tenant), new("oid", User), new("scp", "other.scope " + Scope)];

    public string Token(IEnumerable<Claim>? claims = null, string? issuer = null, string? audience = null,
        DateTime? expires = null, bool unsigned = false, SecurityKey? signingKey = null, bool omitExpiration = false)
    {
        var credentials = unsigned ? null : new SigningCredentials(
            signingKey ?? new RsaSecurityKey(rsa) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256);
        var token = new JwtSecurityToken(issuer ?? Issuer, audience ?? Audience, claims ?? ValidClaims(),
            DateTime.UtcNow.AddMinutes(-10), omitExpiration ? null : expires ?? DateTime.UtcNow.AddMinutes(5), credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public HttpClient AuthorizedClient(string? token = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token ?? Token());
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            rsa.Dispose();
            Storage.Dispose();
        }
    }
}