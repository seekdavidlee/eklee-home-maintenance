namespace Eklee.HomeMaintenance.Models;

/// <summary>A named piece of equipment that can be linked to maintenance activities.</summary>
public sealed record Equipment(long Id, string Name, string? SerialNumber, string? ManufacturerName,
    string? WarrantyDate, string? WarrantyDetails, string? PurchaseDate, string? Notes);

/// <summary>Equipment name and optional identifying, purchase, and warranty information.</summary>
public sealed record EquipmentRequest(string? Name, string? SerialNumber, string? ManufacturerName,
    string? WarrantyDate, string? WarrantyDetails, string? PurchaseDate, string? Notes);