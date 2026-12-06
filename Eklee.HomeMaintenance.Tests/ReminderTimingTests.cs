using Eklee.HomeMaintenance.Services;

namespace Eklee.HomeMaintenance.Tests;

public sealed class ReminderTimingTests
{
	[Theory]
	[InlineData("America/New_York", 13)]
	[InlineData("America/Chicago", 14)]
	[InlineData("America/Los_Angeles", 16)]
	public void ResolvesCalendarOffsetInTheSelectedZone(string zone, int utcHour)
	{
		var dueDate = new DateOnly(2026, 7, 2);
		Assert.Equal(new DateTimeOffset(2026, 7, 2, utcHour, 0, 0, TimeSpan.Zero),
			ReminderTiming.GetSendTime(dueDate, 0, 9, zone));
		Assert.Equal(new DateTimeOffset(2026, 7, 1, utcHour, 0, 0, TimeSpan.Zero),
			ReminderTiming.GetSendTime(dueDate, 1, 9, zone));
	}

	[Theory]
	[InlineData("America/New_York", 5)]
	[InlineData("America/Chicago", 6)]
	[InlineData("America/Los_Angeles", 8)]
	public void SkipsMissingHourAndUsesFirstRepeatedHour(string zone, int utcHour)
	{
		Assert.Null(ReminderTiming.GetSendTime(new DateOnly(2026, 3, 8), 0, 2, zone));
		Assert.Equal(new DateTimeOffset(2026, 11, 1, utcHour, 0, 0, TimeSpan.Zero),
			ReminderTiming.GetSendTime(new DateOnly(2026, 11, 1), 0, 1, zone));
	}

	[Theory]
	[InlineData(-1, 9, "America/New_York")]
	[InlineData(0, -1, "America/New_York")]
	[InlineData(0, 24, "America/New_York")]
	[InlineData(0, 9, "UTC")]
	[InlineData(0, 9, null)]
	public void RejectsInvalidSettings(int daysBefore, int hour, string? zone)
	{
		Assert.False(ReminderTiming.IsValid(daysBefore, hour, zone));
	}

	[Fact]
	public void SkipsTimesOutsideTheSupportedCalendar()
	{
		Assert.Null(ReminderTiming.GetSendTime(DateOnly.MinValue, 1, 0, "America/New_York"));
		Assert.Null(ReminderTiming.GetSendTime(DateOnly.MaxValue, 0, 23, "America/New_York"));
	}
}