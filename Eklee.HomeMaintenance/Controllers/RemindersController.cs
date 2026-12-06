using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eklee.HomeMaintenance.Controllers;

[ApiController]
[Produces("application/json")]
[ProducesResponseType<ErrorEnvelope>(401)]
[ProducesResponseType<ErrorEnvelope>(403)]
[ProducesResponseType<ErrorEnvelope>(404)]
public sealed class RemindersController(ReminderSettingsService service) : ControllerBase
{
    [HttpGet("api/reminders/status")]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    public Task<ReminderFeatureStatus> Status(CancellationToken cancellationToken) => service.GetStatusAsync(cancellationToken);

    [HttpGet("api/reminders/smtp")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    public async Task<ActionResult<SmtpSettings>> GetSmtp(CancellationToken cancellationToken)
    {
        var settings = await service.GetSmtpAsync(cancellationToken);
        return settings is null ? NoContent() : Ok(settings);
    }

    [HttpPut("api/reminders/smtp")]
    [Authorize(Policy = AdminRequirement.PolicyName)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public Task<SmtpSettings> SaveSmtp(SmtpSettingsRequest request, CancellationToken cancellationToken) =>
        service.SaveSmtpAsync(request, cancellationToken);

    [HttpGet("api/activities/{activityId:long}/reminders")]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    public Task<IReadOnlyList<ActivityReminder>> List(long activityId, CancellationToken cancellationToken) =>
        service.ListAsync(activityId, cancellationToken);

    [HttpPost("api/activities/{activityId:long}/reminders")]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    [ProducesResponseType<ActivityReminder>(201)]
    [ProducesResponseType<ErrorEnvelope>(409)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public async Task<ActionResult<ActivityReminder>> Create(long activityId, ActivityReminderRequest request,
        CancellationToken cancellationToken)
    {
        var saved = await service.SaveAsync(activityId, null, request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { activityId, id = saved.Id }, saved);
    }

    [HttpGet("api/activities/{activityId:long}/reminders/{id:long}")]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    public async Task<ActionResult<ActivityReminder>> Get(long activityId, long id, CancellationToken cancellationToken)
    {
        Extensions.ValidateId(id);
        var reminders = await service.ListAsync(activityId, cancellationToken);
        return reminders.FirstOrDefault(reminder => reminder.Id == id) is { } found ? Ok(found) : NotFound();
    }

    [HttpPut("api/activities/{activityId:long}/reminders/{id:long}")]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    [ProducesResponseType<ErrorEnvelope>(409)]
    [ProducesResponseType<ErrorEnvelope>(422)]
    public Task<ActivityReminder> Update(long activityId, long id, ActivityReminderRequest request,
        CancellationToken cancellationToken) => service.SaveAsync(activityId, id, request, cancellationToken);

    [HttpDelete("api/activities/{activityId:long}/reminders/{id:long}")]
    [Authorize(Policy = SingleUserRequirement.PolicyName)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Delete(long activityId, long id, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(activityId, id, cancellationToken);
        return NoContent();
    }
}