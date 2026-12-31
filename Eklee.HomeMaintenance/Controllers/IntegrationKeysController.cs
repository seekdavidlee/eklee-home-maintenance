using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Route("api/integration-keys")]
[Authorize(Policy = AdminRequirement.PolicyName)]
[Produces("application/json")]
[ProducesResponseType<ErrorEnvelope>(400)]
[ProducesResponseType<ErrorEnvelope>(401)]
[ProducesResponseType<ErrorEnvelope>(403)]
[ProducesResponseType<ErrorEnvelope>(503)]
public sealed class IntegrationKeysController(IntegrationKeyService service, IntegrationProxySettings proxySettings) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<IntegrationKey>> List(int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default) => service.ListAsync(page, pageSize, cancellationToken);

    [HttpGet("proxy")]
    public async Task<IntegrationProxySetting> GetProxy(CancellationToken cancellationToken) =>
        new(IntegrationProxySettings.FormatAddresses(await proxySettings.GetAsync(cancellationToken)));

    [HttpPut("proxy")]
    public async Task<ActionResult<IntegrationProxySetting>> SetProxy(IntegrationProxySetting request,
        CancellationToken cancellationToken)
    {
        var addresses = IntegrationProxySettings.ParseAddresses(request.TrustedProxyIp);
        if (addresses is null)
        {
            return BadRequest(Extensions.Envelope(ErrorCode.BAD_REQUEST, "Enter up to 16 non-loopback unicast IP addresses."));
        }

        await proxySettings.SaveAsync(addresses, cancellationToken);
        return new IntegrationProxySetting(IntegrationProxySettings.FormatAddresses(addresses));
    }

    [HttpPost]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<CreatedIntegrationKey>(201)]
    public async Task<ActionResult<CreatedIntegrationKey>> Create(CreateIntegrationKeyRequest request,
        CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim();
        if (name is null || name.Length is < 1 or > 200 || !(request.ReadActivities || request.ReadMaintenanceEntries))
        {
            return BadRequest(Extensions.Envelope(ErrorCode.BAD_REQUEST,
                "Enter an integration name up to 200 characters and select at least one read permission."));
        }
        var created = await service.CreateAsync(name, request.ReadActivities, request.ReadMaintenanceEntries, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPost("{id:long}/revoke")]
    [ProducesResponseType(204)]
    [ProducesResponseType<ErrorEnvelope>(404)]
    public async Task<IActionResult> Revoke(long id, CancellationToken cancellationToken)
    {
        return await service.RevokeAsync(id, cancellationToken)
            ? NoContent() : NotFound(Extensions.Envelope(ErrorCode.NOT_FOUND, "Integration key not found."));
    }
}