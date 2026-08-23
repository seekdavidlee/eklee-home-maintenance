namespace HomeMaintenance.Api.Models;

public sealed record MaintenanceInterval(int Every, RecurrenceUnit Unit);

public enum RecurrenceUnit
{
    Days,
    Weeks,
    Months,
    Years
}
