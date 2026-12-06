using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Route("api/access")]
[Authorize(Policy = DelegatedIdentityRequirement.PolicyName)]
[Produces("application/json")]
[ProducesResponseType<ErrorEnvelope>(401)]
[ProducesResponseType<ErrorEnvelope>(403)]
[ProducesResponseType<ErrorEnvelope>(500)]
[ProducesResponseType<ErrorEnvelope>(503)]
public sealed class AccessController(AccessRequestService service, IOptions<EntraOptions> options, SqliteDatabase database) : ControllerBase
{
    [HttpGet("me")]
    public async Task<ActionResult<AccessStatus>> Me(CancellationToken cancellationToken)
    {
        DelegatedIdentity.TryGet(User, options.Value, out var tenant, out var user);
        if (user == Guid.Parse(options.Value.AllowedUserObjectId))
        {
            return Ok(new AccessStatus("Admin", null, database.DevMode));
        }
        var request = await service.FindAsync(tenant, user, cancellationToken);
        return Ok(new AccessStatus(request?.Status == "Approved" ? "Member" : "None", request?.Status));
    }

    [HttpPost("requests")]
    [ProducesResponseType<ErrorEnvelope>(409)]
    public async Task<ActionResult<AccessStatus>> Submit(CancellationToken cancellationToken)
    {
        DelegatedIdentity.TryGet(User, options.Value, out var tenant, out var user);
        if (user == Guid.Parse(options.Value.AllowedUserObjectId))
        {
            throw new ApiException(409, ErrorCode.CONFLICT, "The Admin does not need an access request.");
        }
        var request = await service.SubmitAsync(tenant, user, User.FindFirst("name")?.Value,
            User.FindFirst("email")?.Value ?? User.FindFirst("preferred_username")?.Value, cancellationToken);
        return Ok(new AccessStatus("None", request.Status));
    }

    [HttpGet("requests")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    public async Task<ActionResult<PagedResult<AccessRequest>>> List(string status = "Pending", int page = 1,
        int pageSize = 20, CancellationToken cancellationToken = default)
    {
        return Ok(await service.ListAsync(status, page, pageSize, cancellationToken));
    }

    [HttpPost("requests/{id:long}/approve")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    [ProducesResponseType(204)]
    [ProducesResponseType<ErrorEnvelope>(409)]
    public Task<IActionResult> Approve(long id, CancellationToken cancellationToken) => Decide(id, "approve", cancellationToken);

    [HttpPost("requests/{id:long}/decline")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    [ProducesResponseType(204)]
    [ProducesResponseType<ErrorEnvelope>(409)]
    public Task<IActionResult> Decline(long id, CancellationToken cancellationToken) => Decide(id, "decline", cancellationToken);

    [HttpPost("requests/{id:long}/revoke")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    [ProducesResponseType(204)]
    [ProducesResponseType<ErrorEnvelope>(409)]
    public Task<IActionResult> Revoke(long id, CancellationToken cancellationToken) => Decide(id, "revoke", cancellationToken);

    private async Task<IActionResult> Decide(long id, string operation, CancellationToken cancellationToken)
    {
        DelegatedIdentity.TryGet(User, options.Value, out var tenant, out var admin);
        await service.ChangeStatusAsync(id, operation, tenant, admin, cancellationToken);
        return NoContent();
    }
}