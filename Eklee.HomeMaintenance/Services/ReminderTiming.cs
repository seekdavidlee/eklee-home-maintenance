namespace Eklee.HomeMaintenance.Services;

public static class ReminderTiming
{
    private static readonly Dictionary<string, TimeZoneInfo> Zones = new(StringComparer.Ordinal)
    {
        ["America/New_York"] = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"),
        ["America/Chicago"] = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago"),
        ["America/Los_Angeles"] = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles"),
    };

    public static bool IsValid(int daysBefore, int localHour, string? timeZone) =>
        daysBefore >= 0 && localHour is >= 0 and <= 23 && timeZone is not null && Zones.ContainsKey(timeZone);

    public static DateTimeOffset? GetSendTime(DateOnly dueDate, int daysBefore, int localHour, string timeZone)
    {
        if (!IsValid(daysBefore, localHour, timeZone) || daysBefore > dueDate.DayNumber)
        {
            return null;
        }

        var local = dueDate.AddDays(-daysBefore).ToDateTime(new TimeOnly(localHour, 0));
        var zone = Zones[timeZone];
        if (zone.IsInvalidTime(local))
        {
            return null;
        }

				var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
				var ticks = local.Ticks - offset.Ticks;
				return ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
		}
}