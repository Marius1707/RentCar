using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Identity.Domain.Users;

public static class UserErrors
{
    public static Error NotFound(Guid id) =>
        Error.NotFound("Identity.User.NotFound", $"User '{id}' was not found.");

    public static Error InvalidCredentials =>
        Error.Unauthorized("Identity.InvalidCredentials", "Invalid email or password.");

    public static Error InvalidRefreshToken =>
        Error.Unauthorized("Identity.InvalidRefreshToken", "The refresh token is invalid or expired.");

    public static Error RefreshTokenReused =>
        Error.Unauthorized(
            "Identity.RefreshTokenReused",
            "This refresh token was already used. All sessions were revoked; please log in again.");

    public static Error DuplicateEmail(string email) =>
        Error.Conflict("Identity.User.DuplicateEmail", $"A user with email '{email}' already exists.");

    public static Error DuplicateIdnp =>
        Error.Conflict("Identity.User.DuplicateIdnp", "A client with this IDNP already exists.");

    public static Error PartnerRequired(UserRole role) =>
        Error.Validation("Identity.User.PartnerRequired", $"A {role} must belong to a partner (PartnerId is required).");

    public static Error PartnerNotAllowed(UserRole role) =>
        Error.Validation("Identity.User.PartnerNotAllowed", $"A {role} cannot belong to a partner.");

    public static Error UnknownPartner(Guid partnerId) =>
        Error.Validation("Identity.User.UnknownPartner", $"Partner '{partnerId}' does not exist.");

    public static Error StaffRoleRequired =>
        Error.Validation("Identity.User.StaffRoleRequired", "Clients register themselves; staff users must be Operator, Mechanic or Admin.");

    public static Error NotAClient =>
        Error.Conflict("Identity.User.NotAClient", "The user is not a client.");

    public static Error AlreadyBlacklisted =>
        Error.Conflict("Identity.Client.AlreadyBlacklisted", "The client is already blacklisted.");

    public static Error NotBlacklisted =>
        Error.Conflict("Identity.Client.NotBlacklisted", "The client is not blacklisted.");

    public static Error LockedOut(DateTime until) =>
        Error.RateLimited("Identity.LockedOut", $"Too many failed attempts; the account is locked until {until:HH:mm} UTC.",
            new Dictionary<string, string[]> { ["retryAfterUtc"] = [until.ToString("O")] });

    public static Error TwoFactorSetupNotStarted =>
        Error.Conflict("Identity.TwoFactor.SetupNotStarted", "Start the two-factor setup first.");

    public static Error InvalidTwoFactorCode =>
        Error.Unauthorized("Identity.TwoFactor.InvalidCode", "The authentication code is not valid.");

    public static Error InvalidTwoFactorToken =>
        Error.Unauthorized("Identity.TwoFactor.InvalidToken", "The sign-in step expired; log in again.");

    public static Error TwoFactorRequired =>
        Error.Conflict("Identity.TwoFactor.Required", "Two-factor authentication is mandatory for this role and cannot be turned off.");

    public static Error TwoFactorAlreadyEnabled =>
        Error.Conflict("Identity.TwoFactor.AlreadyEnabled", "Two-factor authentication is already on.");

    public static Error WrongPassword =>
        Error.Validation("Identity.WrongPassword", "The current password is not correct.");

    public static Error ConsentRequired =>
        Error.Validation("Identity.ConsentRequired", "The terms and the processing of personal data must be accepted.");

    public static Error AlreadyAnonymized =>
        Error.Conflict("Identity.AlreadyAnonymized", "The client's data was already erased.");

    public static Error OpenBookings =>
        Error.Conflict("Identity.Erasure.OpenBookings", "The client has bookings in progress; erasure is possible after they are closed.");

    public static Error PhotoNotFound(Guid id) =>
        Error.NotFound("Identity.DocumentPhoto.NotFound", $"Document photo '{id}' was not found.");

    public static Error InvalidPhoto =>
        Error.Validation("Identity.DocumentPhoto.Invalid", "Send a JPEG or PNG image (base64), at most 4 MB.");

    public static Error Unauthenticated =>
        Error.Unauthorized("Identity.Unauthenticated", "Authentication is required.");
}
