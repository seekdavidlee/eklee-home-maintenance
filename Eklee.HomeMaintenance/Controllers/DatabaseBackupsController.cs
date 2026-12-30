using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Route("api/database/backups")]
[Authorize(Policy = AdminRequirement.PolicyName)]
[Produces("application/json")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ErrorEnvelope>(401)]
[ProducesResponseType<ErrorEnvelope>(403)]
[ProducesResponseType<ErrorEnvelope>(503)]
public sealed class DatabaseBackupsController(DatabaseBackupService backups, BackupSasSettings sas) : ControllerBase
{
    public sealed record SasRequest(string? ConnectionString);

    [HttpGet("sas")]
    public async Task<ActionResult<BackupSasStatus>> GetSas(CancellationToken cancellationToken) =>
        Ok(await sas.GetStatusAsync(cancellationToken));

    [HttpPut("sas")]
    [RequestSizeLimit(8192)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public async Task<ActionResult<BackupSasStatus>> SaveSas(SasRequest request, CancellationToken cancellationToken) =>
        Ok(await sas.SaveAsync(request.ConnectionString, cancellationToken));

    [HttpDelete("sas")]
    public IActionResult RemoveSas()
    {
        sas.Remove();
        return NoContent();
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DatabaseBackupSummary>>> List(CancellationToken cancellationToken) =>
        Ok(await backups.ListAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        await backups.CreateAsync(cancellationToken);
        return NoContent();
    }

    [HttpDelete("{id}")]
    [ProducesResponseType<ErrorEnvelope>(400)]
    [ProducesResponseType<ErrorEnvelope>(404)]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        await backups.DeleteAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpPost("{id}/restore")]
    [ProducesResponseType<ErrorEnvelope>(400)]
    [ProducesResponseType<ErrorEnvelope>(404)]
    [ProducesResponseType<ErrorEnvelope>(409)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public async Task<IActionResult> Restore(string id, CancellationToken cancellationToken)
    {
        await backups.RestoreAsync(id, cancellationToken);
        return NoContent();
    }
}