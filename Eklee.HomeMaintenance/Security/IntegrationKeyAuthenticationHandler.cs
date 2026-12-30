using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Eklee.HomeMaintenance.Security;

public sealed class IntegrationReadRequirement(string permission) : SingleUserRequirement
{
    public const string Activities = "ReadActivities";
    public const string MaintenanceEntries = "ReadMaintenanceEntries";
    public string Permission { get; } = permission;
}

public sealed class IntegrationKeyAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, IntegrationKeyService keys, IntegrationProxySettings proxySettings)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "IntegrationKey";
    public const string ReadScheme = "EntraOrIntegrationKey";
    internal const string PermissionClaim = "integration_permission";

    internal static bool IsIntegrationCredential(HttpRequest request) => ReadCredential(request) is not null;

    private static AuthenticationHeaderValue? ReadCredential(HttpRequest request)
    {
        var values = request.Headers.Authorization;
        return values.Count == 1 && AuthenticationHeaderValue.TryParse(values[0], out var header)
            && header.Scheme.Equals(SchemeName, StringComparison.OrdinalIgnoreCase) ? header : null;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!HttpMethods.IsGet(Request.Method) || ReadCredential(Request)?.Parameter is not { } key
            || (!Request.IsHttps && !await IsTrustedProxyHttpsAsync()))
        {
            return AuthenticateResult.Fail("Integration key authentication failed.");
        }
        var permissions = await keys.VerifyAsync(key, Context.RequestAborted);
        if (permissions is not { } granted)
        {
            return AuthenticateResult.Fail("Integration key authentication failed.");
        }
        var identity = new ClaimsIdentity(SchemeName);
        if (granted.ReadActivities)
        {
            identity.AddClaim(new Claim(PermissionClaim, IntegrationReadRequirement.Activities));
        }
        if (granted.ReadMaintenanceEntries)
        {
            identity.AddClaim(new Claim(PermissionClaim, IntegrationReadRequirement.MaintenanceEntries));
        }
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    private async Task<bool> IsTrustedProxyHttpsAsync()
    {
        var schemes = Request.Headers["X-Forwarded-Proto"];
        if (schemes.Count != 1 || !string.Equals(schemes[0], "https", StringComparison.OrdinalIgnoreCase)
            || Context.Connection.RemoteIpAddress is not { } peer)
        {
            return false;
        }

        var proxy = await proxySettings.GetAsync(Context.RequestAborted);
        return proxy is not null && proxy.Equals(IntegrationProxySettings.NormalizeAddress(peer));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = SchemeName;
        return base.HandleChallengeAsync(properties);
    }
}