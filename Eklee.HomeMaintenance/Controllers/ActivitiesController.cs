using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Route("api/activities")]
[Produces("application/json")]
[ProducesResponseType<ErrorEnvelope>(400)]
[ProducesResponseType<ErrorEnvelope>(401)]
[ProducesResponseType<ErrorEnvelope>(403)]
[ProducesResponseType<ErrorEnvelope>(404)]
[ProducesResponseType<ErrorEnvelope>(500)]
[ProducesResponseType<ErrorEnvelope>(503)]
public sealed class ActivitiesController(IActivityService service) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    [ProducesResponseType<Activity>(201)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public async Task<ActionResult<Activity>> Create(ActivityRequest request, CancellationToken cancellationToken)
    {
        var activity = await service.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = activity.Id }, activity);
    }

    [HttpGet]
    [Authorize(Policy = IntegrationReadRequirement.Activities)]
    public async Task<ActionResult<PagedResult<Activity>>> List(int page = 1, int pageSize = 20,
        bool includeArchived = false, CancellationToken cancellationToken = default)
    {
        return Ok(await service.ListAsync(page, pageSize, includeArchived, cancellationToken));
    }

    [HttpGet("{id}")]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    public async Task<ActionResult<Activity>> Get(long id, CancellationToken cancellationToken)
    {
        return Ok(await service.GetAsync(id, cancellationToken));
    }

    [HttpPut("{id}")]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public async Task<ActionResult<Activity>> Update(long id, ActivityRequest request, CancellationToken cancellationToken)
    {
        return Ok(await service.UpdateAsync(id, request, cancellationToken));
    }

    [HttpPost("{id}/archive")]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    public async Task<ActionResult<Activity>> Archive(long id, CancellationToken cancellationToken)
    {
        return Ok(await service.ArchiveAsync(id, cancellationToken));
    }
}