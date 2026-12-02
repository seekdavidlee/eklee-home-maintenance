using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Route("api/maintenance-entries")]
[Authorize(Policy = SingleUserRequirement.PolicyName)]
[Produces("application/json")]
[ProducesResponseType<ErrorEnvelope>(400)]
[ProducesResponseType<ErrorEnvelope>(401)]
[ProducesResponseType<ErrorEnvelope>(403)]
[ProducesResponseType<ErrorEnvelope>(404)]
[ProducesResponseType<ErrorEnvelope>(500)]
[ProducesResponseType<ErrorEnvelope>(503)]
public sealed class MaintenanceEntriesController(IMaintenanceEntryService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<MaintenanceEntry>(201)]
    [ProducesResponseType<ErrorEnvelope>(409)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public async Task<ActionResult<MaintenanceEntry>> Create(MaintenanceEntryRequest request, CancellationToken cancellationToken)
    {
        var entry = await service.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = entry.Id }, entry);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<MaintenanceEntry>>> List(int page = 1, int pageSize = 20,
        long? activityId = null, string? fromDate = null, string? toDate = null, CancellationToken cancellationToken = default)
    {
        return Ok(await service.ListAsync(new HistoryQuery(page, pageSize, activityId, fromDate, toDate), cancellationToken));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<MaintenanceEntry>> Get(long id, CancellationToken cancellationToken)
    {
        return Ok(await service.GetAsync(id, cancellationToken));
    }

    [HttpPut("{id}")]
    [ProducesResponseType<ErrorEnvelope>(409)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public async Task<ActionResult<MaintenanceEntry>> Update(long id, MaintenanceEntryRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await service.UpdateAsync(id, request, cancellationToken));
    }

    [HttpDelete("{id}")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, cancellationToken);
        return NoContent();
    }
}