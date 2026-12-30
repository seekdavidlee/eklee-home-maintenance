using System.Security.Claims;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Eklee.HomeMaintenance.Security;

public class SingleUserRequirement : IAuthorizationRequirement
{
    public const string PolicyName = "SingleUser";
}

public sealed class DelegatedIdentityRequirement : IAuthorizationRequirement
{
    public const string PolicyName = "DelegatedIdentity";
}

public sealed class AdminRequirement : IAuthorizationRequirement
{
    public const string PolicyName = "Admin";
}

public static class DelegatedIdentity
{
    public static bool TryGet(ClaimsPrincipal principal, EntraOptions configuration, out Guid tenant, out Guid user)
    {
        tenant = Guid.Empty;
        user = Guid.Empty;
        if (!configuration.IsConfigured)
        {
            return false;
        }
        foreach (var identity in principal.Identities.Where(identity => identity.IsAuthenticated))
        {
            var tenants = identity.FindAll("tid").ToArray();
            var users = identity.FindAll("oid").ToArray();
            var scopes = identity.FindAll("scp").ToArray();
            if (tenants.Length == 1 && users.Length == 1
                && Guid.TryParse(tenants[0].Value, out var parsedTenant) && parsedTenant == Guid.Parse(configuration.TenantId)
                && Guid.TryParse(users[0].Value, out var parsedUser) && parsedUser != Guid.Empty
#if RUNNER_E2E
                && parsedUser == Guid.Parse(configuration.AllowedUserObjectId)
                && scopes.Length == 0
                && identity.FindAll("azp").Select(claim => claim.Value).SequenceEqual([configuration.E2eClientId], StringComparer.OrdinalIgnoreCase)
                && identity.HasClaim("roles", "E2E.Tester"))
#else
                && scopes.Length == 1
                && scopes[0].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Contains(configuration.RequiredScope, StringComparer.Ordinal))
#endif
            {
                tenant = parsedTenant;
                user = parsedUser;
                return true;
            }
        }
        return false;
    }
}

public sealed class DelegatedIdentityAuthorizationHandler(IOptions<EntraOptions> options)
    : AuthorizationHandler<DelegatedIdentityRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, DelegatedIdentityRequirement requirement)
    {
        if (DelegatedIdentity.TryGet(context.User, options.Value, out _, out _))
        {
            context.Succeed(requirement);
        }
        return Task.CompletedTask;
    }
}

public sealed class AdminAuthorizationHandler(IOptions<EntraOptions> options)
    : AuthorizationHandler<AdminRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AdminRequirement requirement)
    {
        if (DelegatedIdentity.TryGet(context.User, options.Value, out _, out var user)
            && user == Guid.Parse(options.Value.AllowedUserObjectId))
        {
            context.Succeed(requirement);
        }
        return Task.CompletedTask;
    }
}

public sealed class SingleUserAuthorizationHandler(IOptions<EntraOptions> options, AccessRequestService? requests = null)
    : AuthorizationHandler<SingleUserRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SingleUserRequirement requirement)
    {
        if (requirement is IntegrationReadRequirement integration && context.User.Identity is ClaimsIdentity identity
            && identity.AuthenticationType == IntegrationKeyAuthenticationHandler.SchemeName)
        {
            if (identity.HasClaim(IntegrationKeyAuthenticationHandler.PermissionClaim, integration.Permission))
            {
                context.Succeed(requirement);
            }
            return;
        }
        var configuration = options.Value;
        if (!DelegatedIdentity.TryGet(context.User, configuration, out var tenant, out var user))
        {
            context.Fail();
            return;
        }
        if (user == Guid.Parse(configuration.AllowedUserObjectId)
            || (requests is not null && (await requests.FindAsync(tenant, user))?.Status == "Approved"))
        {
            context.Succeed(requirement);
            return;
        }
        context.Fail();
    }
}