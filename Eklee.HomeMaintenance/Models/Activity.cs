namespace Eklee.HomeMaintenance.Models;

public sealed record Activity(long Id, string Name, string? Description, bool IsArchived);