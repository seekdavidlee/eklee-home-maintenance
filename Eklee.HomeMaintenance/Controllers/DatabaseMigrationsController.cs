using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Route("api/database/migrations")]
[Authorize(Policy = AdminRequirement.PolicyName)]
[Produces("application/json")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ErrorEnvelope>(401)]
[ProducesResponseType<ErrorEnvelope>(403)]
[ProducesResponseType<ErrorEnvelope>(404)]
[ProducesResponseType<ErrorEnvelope>(500)]
[ProducesResponseType<ErrorEnvelope>(503)]
public sealed class DatabaseMigrationsController(SqliteDatabase database) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<MigrationStatus>> Get(CancellationToken cancellationToken)
    {
        RequireDevMode();
        return Ok(await database.GetMigrationsAsync(cancellationToken));
    }

    [HttpPost("{version}/rollback")]
    [ProducesResponseType<ErrorEnvelope>(409)]
    public Task<ActionResult<MigrationStatus>> Rollback(string version, CancellationToken cancellationToken) =>
        ChangeAsync(version, true, cancellationToken);

    [HttpPost("{version}/push")]
    [ProducesResponseType<ErrorEnvelope>(409)]
    public Task<ActionResult<MigrationStatus>> Push(string version, CancellationToken cancellationToken) =>
        ChangeAsync(version, false, cancellationToken);

    private async Task<ActionResult<MigrationStatus>> ChangeAsync(string version, bool rollback, CancellationToken cancellationToken)
    {
        RequireDevMode();
        var status = await database.ChangeMigrationAsync(version, rollback, cancellationToken);
        if (status is null)
        {
            throw new ApiException(409, ErrorCode.CONFLICT, "This migration is no longer eligible. Refresh the migration list and try again.");
        }
        return Ok(status);
    }

    private void RequireDevMode()
    {
        if (!database.DevMode)
        {
            throw new ApiException(404, ErrorCode.NOT_FOUND, "Database migration management is unavailable.");
        }
    }
}