using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Eklee.HomeMaintenance.Security;

public sealed class SingleUserRequirement : IAuthorizationRequirement
{
    public const string PolicyName = "SingleUser";
}

public sealed class SingleUserAuthorizationHandler(IOptions<EntraOptions> options)
    : AuthorizationHandler<SingleUserRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, SingleUserRequirement requirement)
    {
        var configuration = options.Value;
        if (!configuration.IsConfigured)
        {
            context.Fail();
            return Task.CompletedTask;
        }
        foreach (var identity in context.User.Identities.Where(identity => identity.IsAuthenticated))
        {
            var tenants = identity.FindAll("tid").ToArray();
            var users = identity.FindAll("oid").ToArray();
            var scopes = identity.FindAll("scp").ToArray();
            if (tenants.Length == 1 && users.Length == 1
                && Guid.TryParse(tenants[0].Value, out var tenant) && tenant == Guid.Parse(configuration.TenantId)
                && Guid.TryParse(users[0].Value, out var user) && user == Guid.Parse(configuration.AllowedUserObjectId)
#if RUNNER_E2E
                && scopes.Length == 0
                && identity.FindAll("azp").Select(claim => claim.Value).SequenceEqual([configuration.E2eClientId], StringComparer.OrdinalIgnoreCase)
                && identity.HasClaim("roles", "E2E.Tester"))
#else
                && scopes.Length == 1
                && scopes[0].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Contains(configuration.RequiredScope, StringComparer.Ordinal))
#endif
            {
                context.Succeed(requirement);
                return Task.CompletedTask;
            }
        }
        context.Fail();
        return Task.CompletedTask;
    }
}