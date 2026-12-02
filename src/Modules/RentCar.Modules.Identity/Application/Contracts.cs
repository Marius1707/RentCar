using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Auth;

namespace RentCar.Modules.Identity.Application;

/// <summary>Client personal and licence data (spec §5), shared by registration and profile update.</summary>
public interface IClientProfileData
{
    string FirstName { get; }
    string LastName { get; }
    string Phone { get; }
    string Idnp { get; }
    DateOnly DateOfBirth { get; }
    string LicenseNumber { get; }
    string LicenseCategory { get; }
    DateOnly LicenseIssuedOn { get; }
}

public sealed record RegisterClientRequest(
    string Email,
    string Password,
    string FirstName,
    string LastName,
    string Phone,
    string Idnp,
    DateOnly DateOfBirth,
    string LicenseNumber,
    string LicenseCategory,
    DateOnly LicenseIssuedOn,
    bool AcceptTerms = false,
    bool AcceptDataProcessing = false,
    bool AcceptMarketing = false) : IClientProfileData;

public sealed record LoginRequest(string Email, string Password);

public sealed record RefreshTokenRequest(string RefreshToken);

public sealed record CreateStaffUserRequest(
    string Email,
    string Password,
    string FirstName,
    string LastName,
    UserRole Role,
    Guid? PartnerId);

public sealed record UpdateClientProfileRequest(
    string FirstName,
    string LastName,
    string Phone,
    string Idnp,
    DateOnly DateOfBirth,
    string LicenseNumber,
    string LicenseCategory,
    DateOnly LicenseIssuedOn) : IClientProfileData;

public sealed record RejectDocumentsRequest(string Reason);

public sealed record BlacklistClientRequest(string Reason);

public sealed record ClientListQuery
{
    /// <summary>Matches email, name or IDNP.</summary>
    public string? Text { get; init; }

    public VerificationStatus? VerificationStatus { get; init; }

    public bool? IsBlacklisted { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 20;
}

public sealed record ClientProfileDto(
    string Phone,
    string Idnp,
    DateOnly DateOfBirth,
    string LicenseNumber,
    string LicenseCategory,
    DateOnly LicenseIssuedOn,
    VerificationStatus VerificationStatus,
    string? VerificationNote,
    DateTime? VerifiedAt,
    bool IsBlacklisted,
    string? BlacklistReason,
    DateTime? BlacklistedAt,
    int LoyaltyPoints,
    LoyaltyTier LoyaltyTier,
    Guid? CorporateAccountId);

public sealed record UserDto(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    UserRole Role,
    Guid? PartnerId,
    bool IsActive,
    ClientProfileDto? ClientProfile,
    DateTime CreatedAt,
    string PreferredLanguage = "ro",
    bool TwoFactorEnabled = false,
    DateTime? LastLoginAt = null,
    DateTime? LockoutEndUtc = null,
    int FailedSignIns = 0);

public sealed record AuthTokensResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    DateTime RefreshTokenExpiresAt,
    UserDto User)
{
    public string TokenType => "Bearer";
}

internal static class UserMappings
{
    public static UserDto ToDto(this User u) => new(
        u.Id,
        u.Email,
        u.FirstName,
        u.LastName,
        u.Role,
        u.PartnerId,
        u.IsActive,
        u.ClientProfile is { } p
            ? new ClientProfileDto(
                p.Phone,
                p.Idnp,
                p.DateOfBirth,
                p.LicenseNumber,
                p.LicenseCategory,
                p.LicenseIssuedOn,
                p.VerificationStatus,
                p.VerificationNote,
                p.VerifiedAt,
                p.IsBlacklisted,
                p.BlacklistReason,
                p.BlacklistedAt,
                p.LoyaltyPoints,
                p.LoyaltyTier,
                p.CorporateAccountId)
            : null,
        u.CreatedAt,
        u.PreferredLanguage,
        u.TwoFactorEnabled,
        u.LastLoginAt,
        u.LockoutEndUtc,
        u.AccessFailedCount);

    public static ClientProfileDetails ToDetails(this RegisterClientRequest r) =>
        new(r.Phone, r.Idnp, r.DateOfBirth, r.LicenseNumber, r.LicenseCategory, r.LicenseIssuedOn);

    public static ClientProfileDetails ToDetails(this UpdateClientProfileRequest r) =>
        new(r.Phone, r.Idnp, r.DateOfBirth, r.LicenseNumber, r.LicenseCategory, r.LicenseIssuedOn);
}

public sealed record LanguageRequest(string Language);
