using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Route("api/jobs")]
[Produces("application/json")]
[ProducesResponseType<ErrorEnvelope>(401)]
[ProducesResponseType<ErrorEnvelope>(403)]
[ProducesResponseType<ErrorEnvelope>(404)]
public sealed class JobsController(JobsService jobs, ReminderSettingsService settings) : ControllerBase
{
    [HttpGet("scheduler")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    public Task<ReminderSchedulerStatus> SchedulerStatus(CancellationToken cancellationToken) =>
        settings.GetSchedulerAsync(cancellationToken);

    [HttpPut("scheduler")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    public Task<ReminderSchedulerStatus> UpdateScheduler(ReminderSchedulerRequest request, CancellationToken cancellationToken) =>
        settings.SaveSchedulerAsync(request, cancellationToken);

    [HttpGet("executions")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    public Task<PagedResult<JobExecution>> History(int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) =>
        jobs.ListAsync(page, pageSize, cancellationToken);

    [HttpPost("trigger")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    public Task<IReadOnlyList<JobExecution>> Trigger() => jobs.RunAsync("Manual");

    [HttpPost("scheduled")]
    [Authorize(Policy = SchedulerRequirement.PolicyName)]
    public Task<IReadOnlyList<JobExecution>> Scheduled() => jobs.RunAsync("Scheduled");
}