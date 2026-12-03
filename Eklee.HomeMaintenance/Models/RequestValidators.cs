using System.Globalization;
using FluentValidation;

namespace Eklee.HomeMaintenance.Models;

public sealed class ActivityRequestValidator : AbstractValidator<ActivityRequest>
{
    public ActivityRequestValidator()
    {
        RuleFor(request => request.Name).Must(name => !string.IsNullOrWhiteSpace(name))
            .WithMessage("A nonblank name is required.");
        RuleFor(request => request.Name).Must(name => name is null || name.Trim().Length <= 200)
            .WithMessage("Name must contain at most 200 characters after trimming.");
        RuleFor(request => request.Description).MaximumLength(2000);
        RuleFor(request => request.EquipmentId).GreaterThan(0);
        When(request => request.Schedule is not null, () =>
        {
            RuleFor(request => request.Schedule!.Interval).InclusiveBetween(1, 999);
            RuleFor(request => request.Schedule!.Unit).Must(unit => unit is "days" or "weeks" or "months" or "years")
                .WithMessage("Schedule unit must be days, weeks, months, or years.");
            RuleFor(request => request.Schedule!.FirstDueDate).Must(value => CalendarDate.TryParse(value, out _))
                .WithMessage("First due date must be a valid yyyy-MM-dd calendar date.");
        });
    }
}

public sealed class EquipmentRequestValidator : AbstractValidator<EquipmentRequest>
{
    public EquipmentRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(200);
        RuleFor(request => request.SerialNumber).MaximumLength(200);
        RuleFor(request => request.ManufacturerName).MaximumLength(200);
        RuleFor(request => request.WarrantyDetails).MaximumLength(4000);
        RuleFor(request => request.Notes).MaximumLength(300);
        RuleFor(request => request.WarrantyDate).Must(IsOptionalDate)
            .WithMessage("Warranty date must be a valid yyyy-MM-dd calendar date.");
        RuleFor(request => request.PurchaseDate).Must(IsOptionalDate)
            .WithMessage("Purchase date must be a valid yyyy-MM-dd calendar date.");
    }

    private static bool IsOptionalDate(string? value) => value is null || CalendarDate.TryParse(value, out _);
}

public sealed class MaintenanceEntryRequestValidator : AbstractValidator<MaintenanceEntryRequest>
{
    public MaintenanceEntryRequestValidator()
    {
        RuleFor(request => request.ActivityId).GreaterThan(0);
        RuleFor(request => request.MaintenanceDate).Must(value => CalendarDate.TryParse(value, out _))
            .WithMessage("Maintenance date must be a valid yyyy-MM-dd calendar date.");
        RuleFor(request => request.Notes).MaximumLength(4000);
    }
}

public static class CalendarDate
{
    public static bool TryParse(string? value, out DateOnly date)
    {
        date = default;
        return value is { Length: 10 } && DateOnly.TryParseExact(value, "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    public static string Format(DateOnly date)
    {
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}