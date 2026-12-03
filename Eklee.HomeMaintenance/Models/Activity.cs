namespace Eklee.HomeMaintenance.Models;

public sealed record Activity(long Id, string Name, string? Description, bool IsArchived,
	ActivitySchedule? Schedule = null, string? NextDueDate = null);

public sealed record ActivitySchedule(int Interval, string? Unit, string? FirstDueDate);