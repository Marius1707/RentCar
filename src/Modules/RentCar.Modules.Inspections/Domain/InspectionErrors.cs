using RentCar.Shared.Results;

namespace RentCar.Modules.Inspections.Domain;

public static class InspectionErrors
{
    public static Error NotFound(Guid id) => Error.NotFound("Inspections.NotFound", $"Inspection '{id}' was not found.");

    public static Error DamageNotFound(Guid id) => Error.NotFound("Inspections.DamageNotFound", $"Damage '{id}' was not found.");

    public static Error PhotoNotFound(int index) => Error.NotFound("Inspections.PhotoNotFound", $"Photo {index} was not found.");

    public static Error CaseNotFound(Guid id) => Error.NotFound("Inspections.DamageCaseNotFound", $"Damage case '{id}' was not found.");

    public static Error BookingNotFound(Guid id) => Error.Validation("Inspections.BookingNotFound", $"Booking '{id}' does not exist.");

    public static Error VehicleNotFound(Guid id) => Error.Validation("Inspections.VehicleNotFound", $"Vehicle '{id}' does not exist.");

    public static Error BookingRequired(InspectionKind kind) => Error.Validation("Inspections.BookingRequired", $"A {kind} inspection belongs to a booking.");

    public static Error VehicleRequired => Error.Validation("Inspections.VehicleRequired", "A maintenance inspection needs the vehicle.");

    public static Error AlreadyExists(InspectionKind kind, Guid existingId) =>
        new("Inspections.AlreadyExists", $"The booking already has a {kind} inspection ({existingId}).", ErrorType.Conflict,
            new Dictionary<string, string[]> { ["inspectionId"] = [existingId.ToString()] });

    public static Error NotEditable(InspectionStatus status) =>
        Error.Conflict("Inspections.NotEditable", $"The inspection is {status}; only a Draft can be changed.");

    public static Error NotCompleted => Error.Conflict("Inspections.NotCompleted", "The inspection must be completed first.");

    public static Error ReadingsMissing => Error.Validation("Inspections.ReadingsMissing", "Mileage, fuel / battery level and cleanliness must be recorded.");

    public static Error MileageBelowPickup(int pickup) => Error.Validation("Inspections.MileageBelowPickup", $"The mileage cannot be below the pickup reading ({pickup} km).");

    public static Error InvalidReading(string message) => Error.Validation("Inspections.InvalidReading", message);

    public static Error ComponentNotInZone(VehicleZone zone, VehicleComponent component) =>
        Error.Validation("Inspections.ComponentNotInZone", $"{component} is not a component of zone {zone}.");

    public static Error InvalidSeverity => Error.Validation("Inspections.InvalidSeverity", "Severity goes from 1 (cosmetic) to 5 (vehicle unusable).");

    public static Error UnknownChecklistItem(string code) => Error.Validation("Inspections.UnknownChecklistItem", $"Checklist item '{code}' does not exist.");

    public static Error TooManyPhotos(int max) => Error.Validation("Inspections.TooManyPhotos", $"At most {max} photos per damage.");

    public static Error InvalidPhoto(string reason) => Error.Validation("Inspections.InvalidPhoto", reason);

    public static Error AlreadyConfirmed => Error.Conflict("Inspections.AlreadyConfirmed", "The client already confirmed this inspection.");

    public static Error NoClient => Error.Conflict("Inspections.NoClient", "This inspection has no client to confirm it (maintenance).");

    public static Error ContentChanged => Error.Conflict("Inspections.ContentChanged", "The confirmation was given for another content of the report.");

    public static Error DamageCasesPending(int count) =>
        Error.Conflict("Inspections.DamageCasesPending",
            $"{count} damage case(s) of the return inspection are not decided yet (mechanic estimate, operator approval or waiver).");

    public static Error CaseTransition(DamageCaseStatus status, string action) =>
        Error.Conflict("Inspections.DamageCaseTransition", $"Cannot {action} a damage case that is {status}.");

    public static Error InvalidAmount => Error.Validation("Inspections.InvalidAmount", "The amount must be zero or more.");

    public static Error LateDamageOnlyOnReturn => Error.Validation("Inspections.LateDamageOnlyOnReturn", "A damage found later is reported on the return inspection of the booking.");

    public static Error BookingNotClosed => Error.Conflict("Inspections.BookingNotClosed",
        "The booking is not closed yet: add the damage to the return inspection, it is charged at FinishRental.");

    public static Error Forbidden => Error.Forbidden("Inspections.Forbidden", "You are not allowed to perform this action.");
}
