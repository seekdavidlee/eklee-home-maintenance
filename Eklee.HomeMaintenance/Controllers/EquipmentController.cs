using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Route("api/equipment")]
[Authorize(Policy = SingleUserRequirement.PolicyName)]
[Produces("application/json")]
[ProducesResponseType<ErrorEnvelope>(400)]
[ProducesResponseType<ErrorEnvelope>(401)]
[ProducesResponseType<ErrorEnvelope>(403)]
[ProducesResponseType<ErrorEnvelope>(503)]
public sealed class EquipmentController(EquipmentService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<Equipment>(201)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public async Task<ActionResult<Equipment>> Create(EquipmentRequest request, CancellationToken cancellationToken)
    {
        var equipment = await service.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = equipment.Id }, equipment);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<Equipment>>> List(int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        return Ok(await service.ListAsync(page, pageSize, cancellationToken));
    }

    [HttpGet("{id}")]
    [ProducesResponseType<ErrorEnvelope>(404)]
    public async Task<ActionResult<Equipment>> Get(long id, CancellationToken cancellationToken)
    {
        return Ok(await service.GetAsync(id, cancellationToken));
    }

    [HttpPut("{id}")]
    [ProducesResponseType<ErrorEnvelope>(404)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public async Task<ActionResult<Equipment>> Update(long id, EquipmentRequest request, CancellationToken cancellationToken)
    {
        return Ok(await service.UpdateAsync(id, request, cancellationToken));
    }
}