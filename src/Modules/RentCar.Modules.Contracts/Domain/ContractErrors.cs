using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Domain;

public static class ContractErrors
{
    public static Error NotFound(Guid id) => Error.NotFound("Contracts.NotFound", $"Contract '{id}' was not found.");

    public static Error NotFoundForBooking(Guid bookingId) =>
        Error.NotFound("Contracts.NotFoundForBooking", $"No contract has been generated for booking '{bookingId}' yet.");

    public static Error AddendumNotFound(Guid id) => Error.NotFound("Contracts.AddendumNotFound", $"Addendum '{id}' was not found.");

    public static Error VersionNotFound(int version) => Error.NotFound("Contracts.VersionNotFound", $"Version {version} of the contract does not exist.");

    public static Error InvalidStatus(RentalContractStatus status, string action) =>
        Error.Conflict("Contracts.InvalidStatus", $"Cannot {action} a contract that is '{status}'.");

    public static Error Incomplete(IEnumerable<string> missing) =>
        Error.Validation("Contracts.Incomplete", "The contract is missing required parts.", new Dictionary<string, string[]> { ["missing"] = missing.ToArray() });

    public static Error NothingChanged => Error.Validation("Contracts.NothingChanged", "The addendum does not change anything in the contract.");

    public static Error VersionMismatch(int expected, int actual) =>
        Error.Conflict("Contracts.VersionMismatch", $"The change was prepared for version {expected}, the contract is at version {actual}.");

    public static Error SignatureNotRequired(SignatureMethod method) =>
        Error.Conflict("Contracts.SignatureNotRequired", $"A {method} signature is not required for this document.");

    public static Error AlreadySigned(SignatureMethod method) =>
        Error.Conflict("Contracts.AlreadySigned", $"The document already has a {method} signature for this version.");

    public static Error ContentChanged =>
        Error.Conflict("Contracts.ContentChanged", "The document changed after the signature was prepared; sign the current version.");

    public static Error HistoryOutOfOrder(int version) =>
        Error.Conflict("Contracts.HistoryOutOfOrder", $"Version {version} is already in the history (or older than the last saved one).");

    public static Error OtpNotFound(Guid id) => Error.NotFound("Contracts.OtpNotFound", $"Signing code request '{id}' was not found.");

    public static Error OtpExpired => Error.Conflict("Contracts.OtpExpired", "The signing code has expired; request a new one.");

    public static Error OtpInvalid(int attemptsLeft) =>
        Error.Validation("Contracts.OtpInvalid", $"The signing code is wrong. Attempts left: {attemptsLeft}.");

    public static Error OtpTooManyAttempts => Error.Conflict("Contracts.OtpTooManyAttempts", "Too many wrong codes; request a new signing code.");

    public static Error OtpAlreadyUsed => Error.Conflict("Contracts.OtpAlreadyUsed", "This signing code was already used.");

    public static Error OtpSuperseded => Error.Conflict("Contracts.OtpSuperseded", "A newer signing code was requested, or the document changed; use the latest code.");

    public static Error OtpRateLimited(int max, int windowMinutes, DateTime retryAfterUtc) =>
        Error.RateLimited("Contracts.OtpRateLimited",
            $"At most {max} signing codes can be requested in {windowMinutes} minutes; try again after {retryAfterUtc:HH:mm:ss} UTC.",
            new Dictionary<string, string[]> { ["retryAfterUtc"] = [retryAfterUtc.ToString("O")] });

    public static Error PhoneMissing => Error.Validation("Contracts.PhoneMissing", "The client has no phone number for an SMS code; use e-mail.");

    public static Error InvalidSignatureImage(string reason) => Error.Validation("Contracts.InvalidSignatureImage", reason);

    public static Error UnknownPlaceholders(IEnumerable<string> names) =>
        Error.Validation("Contracts.UnknownPlaceholders", $"Unknown placeholders: {string.Join(", ", names.Select(n => "{{" + n + "}}"))}.");

    public static Error NotificationFailed(string message) => Error.Failure("Contracts.NotificationFailed", message);

    public static Error Forbidden => Error.Forbidden("Contracts.Forbidden", "You are not allowed to perform this action.");
}
