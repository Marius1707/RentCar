using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Domain;

public static class BookingErrors
{
    public static Error NotFound(Guid id) => Error.NotFound("Booking.NotFound", $"Booking '{id}' was not found.");

    public static Error CashPaymentNotConfirmed(decimal amount, string currency) =>
        Error.Conflict("Booking.CashPaymentNotConfirmed", $"The cash payment ({amount:0.00} {currency}) has not been confirmed by an operator yet.");

    public static Error ContractMissing =>
        Error.Conflict("Booking.ContractMissing", "The rental contract has not been generated yet; try again in a few seconds.");

    public static Error ContractNotSigned(string number, RentalContractStatus status, bool unsignedAddenda) =>
        Error.Conflict("Booking.ContractNotSigned", unsignedAddenda
            ? $"Contract {number} has an addendum that the client has not signed yet."
            : $"Contract {number} must be signed by the client (OTP + drawn signature) before handover; it is '{status}'.");

    public static Error InvalidTransition(BookingStatus from, BookingAction action) =>
        Error.Conflict("Booking.InvalidTransition", $"Action '{action}' is not allowed while the booking is '{from}'.");

    public static Error VehicleNotFound(Guid vehicleId) =>
        Error.Validation("Booking.VehicleNotFound", $"Vehicle '{vehicleId}' does not exist.");

    public static Error VehicleNotOperational =>
        Error.Conflict("Booking.VehicleNotOperational", "The vehicle is in service, damaged or decommissioned.");

    public static Error VehicleNotAvailable(IReadOnlyDictionary<string, string[]>? alternatives = null) =>
        new("Booking.VehicleNotAvailable", "The vehicle is already booked in this interval (including the preparation buffer).", ErrorType.Conflict, alternatives);

    public static Error VehicleDocumentsInvalid(IEnumerable<string> documents) =>
        Error.Conflict("Booking.VehicleDocumentsInvalid", $"The vehicle has no valid {string.Join(", ", documents)} for the whole rental.");

    public static Error CustomerNotFound => Error.Forbidden("Booking.CustomerNotFound", "Only registered clients can book.");

    public static Error DriverDataMissing =>
        Error.Validation("Booking.DriverDataMissing", "Date of birth and driving licence issue date are required in the profile.");

    public static Error DriverTooYoung(int minAge, VehicleClass vehicleClass) =>
        Error.Conflict("Booking.DriverTooYoung", $"The driver must be at least {minAge} years old for class {vehicleClass}.");

    public static Error LicenseTooRecent(int minYears, VehicleClass vehicleClass) =>
        Error.Conflict("Booking.LicenseTooRecent", $"The driving licence must be at least {minYears} years old for class {vehicleClass}.");

    public static Error LicenseCategoryMissing =>
        Error.Conflict("Booking.LicenseCategoryMissing", "A category B driving licence is required.");

    public static Error CustomerBlacklisted =>
        Error.Forbidden("Booking.CustomerBlacklisted", "The client cannot book: the account is on the blacklist.");

    public static Error DocumentsNotApproved(CustomerVerificationStatus status) =>
        Error.Conflict("Booking.DocumentsNotApproved", $"The client's documents are {status}; they must be approved by an operator before booking.");

    public static Error DepositNotCoverable(decimal amount, string currency) =>
        Error.Conflict("Booking.DepositNotCoverable", $"A deposit of {amount:0.00} {currency} cannot be pre-authorised.");

    public static Error LocationNotOfPartner(Guid locationId) =>
        Error.Validation("Booking.LocationNotOfPartner", $"Location '{locationId}' does not belong to the vehicle's company.");

    public static Error HoldExpired =>
        Error.Conflict("Booking.HoldExpired", "The 15-minute hold has expired; please book again.");

    public static Error HoldNotYetExpired =>
        Error.Conflict("Booking.HoldNotYetExpired", "The hold has not expired yet.");

    public static Error NoShowTooEarly(DateTime allowedFrom) =>
        Error.Conflict("Booking.NoShowTooEarly", $"No-show can be recorded only after {allowedFrom:yyyy-MM-dd HH:mm} UTC (pickup + tolerance).");

    public static Error ExtensionMustBeLater =>
        Error.Validation("Booking.ExtensionMustBeLater", "The new return time must be after the current one.");

    public static Error ReassignDifferentPartnerOrClass =>
        Error.Validation("Booking.ReassignMismatch", "The new vehicle must belong to the same company and class.");

    public static Error ReassignSameVehicle =>
        Error.Validation("Booking.ReassignSameVehicle", "The booking already uses this vehicle.");

    public static Error NothingToUndo => Error.Conflict("Booking.NothingToUndo", "There is no action to undo on this booking.");

    public static Error CannotUndo(string action) =>
        Error.Conflict("Booking.CannotUndo", $"The last action ({action}) cannot be undone.");

    public static Error Forbidden => Error.Forbidden("Booking.Forbidden", "You are not allowed to perform this operation.");

    public static Error ConcurrencyConflict =>
        Error.Conflict("Booking.ConcurrencyConflict", "The booking was modified by someone else. Reload and try again.");
}
