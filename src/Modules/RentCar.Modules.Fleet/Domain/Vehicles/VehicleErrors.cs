using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Domain.Vehicles;

public static class VehicleErrors
{
    public static Error NotFound(Guid id) =>
        Error.NotFound("Fleet.Vehicle.NotFound", $"Vehicle '{id}' was not found.");

    public static Error InvalidTransition(VehicleStatus from, VehicleTransition transition) =>
        Error.Conflict(
            "Fleet.Vehicle.InvalidTransition",
            $"Transition '{transition}' is not allowed while the vehicle is '{from}'.");

    public static Error MandatoryDocumentMissing(VehicleDocumentType type) =>
        Error.Conflict(
            "Fleet.Vehicle.MandatoryDocumentMissing",
            $"The vehicle cannot be reserved: it has no valid {type.ToString().ToUpperInvariant()} (missing, expired or not yet in force).");

    public static Error MileageDecreased(int current, int requested) =>
        Error.Validation(
            "Fleet.Vehicle.MileageDecreased",
            $"Mileage cannot decrease (current {current} km, requested {requested} km).");

    public static Error InvalidDocumentPeriod =>
        Error.Validation("Fleet.Vehicle.InvalidDocumentPeriod", "The expiry date must be after the start date.");

    public static Error CannotDelete(VehicleStatus status) =>
        Error.Conflict(
            "Fleet.Vehicle.CannotDelete",
            $"A vehicle in status '{status}' cannot be deleted. Only Available or Decommissioned vehicles can.");

    public static Error DuplicateVin(string vin) =>
        Error.Conflict("Fleet.Vehicle.DuplicateVin", $"A vehicle with VIN '{vin}' already exists.");

    public static Error DuplicateRegistrationNumber(string number) =>
        Error.Conflict("Fleet.Vehicle.DuplicateRegistrationNumber", $"A vehicle with registration number '{number}' already exists.");

    public static Error UnknownLocation(Guid partnerId, Guid locationId) =>
        Error.Validation(
            "Fleet.Vehicle.UnknownLocation",
            $"Location '{locationId}' does not exist or does not belong to partner '{partnerId}'.");

    public static Error Forbidden =>
        Error.Forbidden("Fleet.Forbidden", "You are not allowed to perform this operation.");

    public static Error ConcurrencyConflict =>
        Error.Conflict("Fleet.Vehicle.ConcurrencyConflict", "The vehicle was modified by someone else. Reload and try again.");

    public static Error TooManyPhotos(int max) =>
        Error.Validation("Fleet.TooManyPhotos", $"A vehicle can have at most {max} photos.");

    public static Error InvalidPhoto =>
        Error.Validation("Fleet.InvalidPhoto", "The photo must be a JPEG or PNG image of at most 5 MB.");

    public static Error PhotoNotFound(string name) =>
        Error.NotFound("Fleet.PhotoNotFound", $"Photo '{name}' was not found.");
}
