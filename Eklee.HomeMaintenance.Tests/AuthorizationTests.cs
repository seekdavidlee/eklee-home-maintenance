using System.Security.Claims;
using System.Security.Cryptography;
using Eklee.HomeMaintenance.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Eklee.HomeMaintenance.Tests;

public sealed class AuthorizationTests
{
    private static EntraOptions Configured() => new()
    {
        TenantId = ApiFactory.Tenant,
        AllowedUserObjectId = ApiFactory.User,
        Audience = ApiFactory.Audience,
        RequiredScope = ApiFactory.Scope
    };

    private static async Task<bool> AuthorizeAsync(ClaimsPrincipal principal, EntraOptions? configuration = null)
    {
        var requirement = new SingleUserRequirement();
        var context = new AuthorizationHandlerContext([requirement], principal, null);
        var handler = new SingleUserAuthorizationHandler(Options.Create(configuration ?? Configured()));
        await handler.HandleAsync(context);
        return context.HasSucceeded;
    }

    [Fact]
    public async Task AuthenticatedAllowedIdentityWithDelegatedScopeSucceeds()
    {
        Assert.True(await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity(ApiFactory.ValidClaims(), "Bearer"))));
    }

    [Theory]
    [InlineData("tid", null)]
    [InlineData("tid", "bad")]
    [InlineData("tid", "00000000-0000-0000-0000-000000000000")]
    [InlineData("oid", null)]
    [InlineData("oid", "bad")]
    [InlineData("oid", "00000000-0000-0000-0000-000000000000")]
    [InlineData("scp", null)]
    [InlineData("scp", "")]
    [InlineData("scp", "maintenance.access.extra")]
    [InlineData("scp", "MAINTENANCE.ACCESS")]
    public async Task MissingWrongOrNonDelegatedClaimsAreDenied(string type, string? value)
    {
        var claims = ApiFactory.ValidClaims().Where(claim => claim.Type != type).ToList();
        if (value is not null)
        {
            claims.Add(new Claim(type, value));
        }
        claims.Add(new Claim("roles", ApiFactory.Scope));
        Assert.False(await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"))));
    }

    [Theory]
    [InlineData("TenantId", "")]
    [InlineData("TenantId", "bad")]
    [InlineData("TenantId", "00000000-0000-0000-0000-000000000000")]
    [InlineData("AllowedUserObjectId", "")]
    [InlineData("AllowedUserObjectId", "bad")]
    [InlineData("AllowedUserObjectId", "00000000-0000-0000-0000-000000000000")]
    [InlineData("Audience", "")]
    [InlineData("Audience", " ")]
    [InlineData("RequiredScope", "")]
    [InlineData("RequiredScope", "two scopes")]
    public async Task MissingOrInvalidConfigurationDeniesAccess(string field, string value)
    {
        var configuration = Configured();
        typeof(EntraOptions).GetProperty(field)!.SetValue(configuration, value);
        Assert.False(await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity(ApiFactory.ValidClaims(), "Bearer")), configuration));
    }

    [Fact]
    public async Task UnauthenticatedDuplicateAndCrossIdentityClaimsDoNotAuthorize()
    {
        Assert.False(await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity(ApiFactory.ValidClaims()))));
        var duplicates = ApiFactory.ValidClaims().Append(new Claim("oid", ApiFactory.User));
        Assert.False(await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity(duplicates, "Bearer"))));
        var identities = new[]
        {
            new ClaimsIdentity(ApiFactory.ValidClaims().Where(claim => claim.Type != "oid"), "Bearer"),
            new ClaimsIdentity([new Claim("oid", ApiFactory.User)], "Bearer")
        };
        Assert.False(await AuthorizeAsync(new ClaimsPrincipal(identities)));
    }

    [Theory]
    [InlineData("unsigned")]
    [InlineData("wrong-signature")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-audience")]
    [InlineData("expired")]
    [InlineData("missing-expiration")]
    [InlineData("malformed")]
    public async Task JwtValidationRejectsInvalidTokensInProcess(string defect)
    {
        using var factory = new ApiFactory();
        using var wrongRsa = RSA.Create(2048);
        var token = defect switch
        {
            "unsigned" => factory.Token(unsigned: true),
            "wrong-signature" => factory.Token(signingKey: new RsaSecurityKey(wrongRsa) { KeyId = "test-key" }),
            "wrong-issuer" => factory.Token(issuer: "https://invalid.test/issuer"),
            "wrong-audience" => factory.Token(audience: "other-audience"),
            "expired" => factory.Token(expires: DateTime.UtcNow.AddMinutes(-1)),
            "missing-expiration" => factory.Token(omitExpiration: true),
            _ => "not-a-jwt"
        };
        using var client = factory.AuthorizedClient(token);
        using var response = await client.GetAsync("/api/activities");
        await ApiContractTests.AssertErrorAsync(response, 401, "UNAUTHORIZED");
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().Scheme);
    }

    [Theory]
    [InlineData("tid", null)]
    [InlineData("tid", "00000000-0000-0000-0000-000000000000")]
    [InlineData("oid", null)]
    [InlineData("oid", "00000000-0000-0000-0000-000000000000")]
    [InlineData("scp", null)]
    [InlineData("scp", "other.scope")]
    public async Task ValidlySignedTokensStillRequireTenantUserAndDelegatedScope(string type, string? value)
    {
        using var factory = new ApiFactory();
        var claims = ApiFactory.ValidClaims().Where(claim => claim.Type != type).ToList();
        if (value is not null)
        {
            claims.Add(new Claim(type, value));
        }
        using var client = factory.AuthorizedClient(factory.Token(claims));
        using var response = await client.GetAsync("/api/activities");
        await ApiContractTests.AssertErrorAsync(response, 403, "FORBIDDEN");
    }

    [Fact]
    public async Task RunnerE2eRoleDoesNotAuthorizeOnTheNormalBuild()
    {
        using var factory = new ApiFactory();
        var claims = ApiFactory.ValidClaims().Where(claim => claim.Type != "scp")
            .Concat([new Claim("roles", "E2E.Tester"), new Claim("azp", Guid.NewGuid().ToString())]);
        using var client = factory.AuthorizedClient(factory.Token(claims));
        using var response = await client.GetAsync("/api/activities");
        await ApiContractTests.AssertErrorAsync(response, 403, "FORBIDDEN");
    }

    [Theory]
    [InlineData("Entra:TenantId")]
    [InlineData("Entra:AllowedUserObjectId")]
    [InlineData("Entra:Audience")]
    [InlineData("Entra:RequiredScope")]
    public async Task MissingConfigurationRejectsEvenAValidSignedToken(string field)
    {
        using var factory = new ApiFactory(overrides: new() { [field] = "" });
        using var client = factory.AuthorizedClient();
        await ApiContractTests.AssertErrorAsync(await client.GetAsync("/api/activities"), 401, "UNAUTHORIZED");
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);
    }

    [Fact]
    public async Task ProductionOptionsHaveNoUnsafeAuthorityWhenConfigurationIsAbsent()
    {
        using var storage = new SqliteFixture();
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:HomeMaintenance"] = storage.ConnectionString }).Build();
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder(new Microsoft.AspNetCore.Builder.WebApplicationOptions
        {
            EnvironmentName = "Production",
            ContentRootPath = storage.Root
        });
        builder.Services.AddHomeMaintenance(configuration, builder.Environment);
        using var app = builder.Build();
        var options = app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get("Bearer");
        Assert.Null(options.Authority);
        Assert.Null(options.MetadataAddress);
        Assert.Null(options.TokenValidationParameters.IssuerSigningKey);
        Assert.True(options.RequireHttpsMetadata);
        Assert.True(options.TokenValidationParameters.RequireSignedTokens);
        Assert.True(options.TokenValidationParameters.ValidateIssuer);
        Assert.True(options.TokenValidationParameters.ValidateAudience);
        Assert.True(options.TokenValidationParameters.ValidateLifetime);
        Assert.True(options.TokenValidationParameters.ValidateIssuerSigningKey);
    }
}