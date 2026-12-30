namespace Eklee.HomeMaintenance.Models;

public sealed record ReminderFeatureStatus(bool Enabled, bool SmtpConfigured);

public sealed record ReminderSchedulerStatus(bool Enabled, int Interval, string Unit)
{
	internal static ReminderSchedulerStatus Default { get; } = new(false, 5, "minutes");
}

public sealed record ReminderSchedulerRequest(bool? Enabled, int? Interval = null, string? Unit = null);

public sealed record SmtpSettings(string Username, string Sender, string Recipient, int Port, string Server);

public sealed record SmtpSettingsRequest(string? Username, string? Sender, string? Recipient, string? Secret, int Port = 587, string? Server = null);

public sealed record ReminderDelivery(string DueDate, string State, string AttemptHour);

public sealed record ActivityReminder(long Id, int DaysBefore, int LocalHour, string TimeZone, bool Recurring, ReminderDelivery? Delivery = null);

public sealed record ActivityReminderRequest(int? DaysBefore, int? LocalHour, string? TimeZone, bool Recurring = false);