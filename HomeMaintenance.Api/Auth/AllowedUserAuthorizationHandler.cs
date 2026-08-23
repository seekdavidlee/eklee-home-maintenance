using Microsoft.AspNetCore.Authorization;

namespace HomeMaintenance.Api.Auth;

public sealed class AllowedUserRequirement : IAuthorizationRequirement;

public sealed class AllowedUserAuthorizationHandler(IConfiguration configuration)
    : AuthorizationHandler<AllowedUserRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AllowedUserRequirement requirement)
    {
        var allowedObjectId = configuration["AllowedUserObjectId"];
        var objectId = context.User.FindFirst("oid")?.Value;

        if (!string.IsNullOrWhiteSpace(allowedObjectId) &&
            string.Equals(allowedObjectId, objectId, StringComparison.OrdinalIgnoreCase))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
