using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Eklee.HomeMaintenance.Security;

public sealed class SchedulerRequirement : IAuthorizationRequirement
{
    public const string PolicyName = "Scheduler";
}

public sealed class SchedulerAuthorizationHandler(IOptions<EntraOptions> entra, IConfiguration configuration)
    : AuthorizationHandler<SchedulerRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, SchedulerRequirement requirement)
    {
        if (!entra.Value.IsConfigured || !Guid.TryParse(configuration["EmailReminders:SchedulerObjectId"], out var scheduler)
            || scheduler == Guid.Empty || scheduler == Guid.Parse(entra.Value.AllowedUserObjectId))
        {
            return Task.CompletedTask;
        }
        foreach (var identity in context.User.Identities.Where(candidate => candidate.IsAuthenticated))
        {
            var tenants = identity.FindAll("tid").Select(claim => claim.Value).ToArray();
            var objects = identity.FindAll("oid").Select(claim => claim.Value).ToArray();
            if (tenants.Length == 1 && Guid.TryParse(tenants[0], out var tenant) && tenant == Guid.Parse(entra.Value.TenantId)
                && objects.Length == 1 && Guid.TryParse(objects[0], out var principal) && principal == scheduler
                && !identity.HasClaim(claim => claim.Type == "scp") && identity.HasClaim("roles", "Jobs.Invoke"))
            {
                context.Succeed(requirement);
            }
        }
        return Task.CompletedTask;
    }
}