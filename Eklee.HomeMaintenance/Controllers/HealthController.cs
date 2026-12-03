using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Route("api/health")]
[AllowAnonymous]
public sealed class HealthController(SqliteDatabase database) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<HealthResponse>(200)]
    [ProducesResponseType<ErrorEnvelope>(503)]
    public async Task<ActionResult<HealthResponse>> Get(CancellationToken cancellationToken)
    {
        await database.HealthAsync(cancellationToken);
        return Ok(new HealthResponse("healthy", new Dictionary<string, string> { ["sqlite"] = "healthy" }));
    }
}