namespace Eklee.HomeMaintenance.Models;

public sealed record ActivityRequest(string? Name, string? Description, ActivitySchedule? Schedule = null, long? EquipmentId = null);