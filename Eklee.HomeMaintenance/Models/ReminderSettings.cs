namespace Eklee.HomeMaintenance.Models;

public sealed record ReminderFeatureStatus(bool Enabled, bool SmtpConfigured);

public sealed record SmtpSettings(string Username, string Sender, string Recipient, int Port, string Server);

public sealed record SmtpSettingsRequest(string? Username, string? Sender, string? Recipient, string? Secret, int Port = 587, string? Server = null);

public sealed record ActivityReminder(long Id, int DaysBefore, int LocalHour, string TimeZone);

public sealed record ActivityReminderRequest(int? DaysBefore, int? LocalHour, string? TimeZone);