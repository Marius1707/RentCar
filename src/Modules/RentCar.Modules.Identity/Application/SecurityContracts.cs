using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Auth;

namespace RentCar.Modules.Identity.Application;

/// <summary>Bound from <c>Identity:Security</c>.</summary>
public sealed class IdentitySecurityOptions
{
    public const string SectionName = "Identity:Security";

    /// <summary>Failed sign-ins (password or 2FA code) before the account is locked.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    public int LockoutMinutes { get; set; } = 15;

    /// <summary>Roles that must use two-factor authentication (setup is forced at the first sign-in).</summary>
    public List<UserRole> TwoFactorRequiredRoles { get; set; } = [UserRole.Admin, UserRole.Operator];

    /// <summary>Name shown in the authenticator app.</summary>
    public string TwoFactorIssuer { get; set; } = "RentCar";

    /// <summary>Lifetime of the token between the password step and the code step.</summary>
    public int TwoFactorLoginTokenMinutes { get; set; } = 5;

    public int RecoveryCodeCount { get; set; } = 8;

    public bool RequiresTwoFactor(UserRole role) => TwoFactorRequiredRoles.Contains(role);
}

/// <summary>Bound from <c>Identity:Privacy</c>.</summary>
public sealed class IdentityPrivacyOptions
{
    public const string SectionName = "Identity:Privacy";

    public string TermsVersion { get; set; } = "2026-11";

    public string DataProcessingVersion { get; set; } = "2026-11";

    public string MarketingVersion { get; set; } = "2026-11";

    /// <summary>Photos of identity documents are deleted this many months after the client's last rental (or the upload, without rentals).</summary>
    public int DocumentPhotoRetentionMonths { get; set; } = 6;

    public double RetentionJobIntervalHours { get; set; } = 24;

    public int MaxDocumentPhotoKb { get; set; } = 4096;
}

public enum TwoFactorTokenPurpose
{
    /// <summary>Password accepted; the TOTP (or recovery) code is next.</summary>
    Login,

    /// <summary>Password accepted for a role that must use 2FA but has not set it up: the first code confirms the setup.</summary>
    Setup
}

/// <summary>Protects the TOTP secrets at rest and issues the short-lived token between the two sign-in steps.</summary>
public interface ITwoFactorProtector
{
    string ProtectSecret(string secret);

    string UnprotectSecret(string protectedSecret);

    string CreateToken(Guid userId, TwoFactorTokenPurpose purpose, TimeSpan lifetime);

    /// <summary>The user id, or null when the token is forged, expired or for another purpose.</summary>
    Guid? ReadToken(string token, TwoFactorTokenPurpose purpose);
}

/// <summary>Where the request comes from (consent records, audit).</summary>
public interface IRequestOrigin
{
    string? IpAddress { get; }
}

// ---------------- DTOs ----------------

public sealed record TwoFactorSetupDto(string Secret, string OtpAuthUri, string Issuer, string Account);

/// <summary>
/// Result of a sign-in step. Either the tokens (<see cref="AccessToken"/> …) or the next step:
/// <see cref="TwoFactorRequired"/> (send the code with <see cref="TwoFactorToken"/>) or <see cref="TwoFactorSetupRequired"/>
/// (add <see cref="TwoFactorSetup"/> to the authenticator app, then send its first code).
/// </summary>
public sealed record LoginResponse(
    string? AccessToken,
    DateTime? AccessTokenExpiresAt,
    string? RefreshToken,
    DateTime? RefreshTokenExpiresAt,
    UserDto? User,
    bool TwoFactorRequired = false,
    bool TwoFactorSetupRequired = false,
    string? TwoFactorToken = null,
    TwoFactorSetupDto? TwoFactorSetup = null,
    IReadOnlyList<string>? RecoveryCodes = null)
{
    public string? TokenType => AccessToken is null ? null : "Bearer";

    public static LoginResponse From(AuthTokensResponse tokens, IReadOnlyList<string>? recoveryCodes = null) =>
        new(tokens.AccessToken, tokens.AccessTokenExpiresAt, tokens.RefreshToken, tokens.RefreshTokenExpiresAt, tokens.User, RecoveryCodes: recoveryCodes);
}

/// <param name="Code">The 6-digit code of the authenticator app, or a recovery code.</param>
public sealed record TwoFactorLoginRequest(string TwoFactorToken, string Code);

public sealed record TwoFactorCodeRequest(string Code);

public sealed record RecoveryCodesDto(IReadOnlyList<string> RecoveryCodes);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record ConsentDto(ConsentType Type, string Version, bool Granted, DateTime RecordedAt);

public sealed record MarketingConsentRequest(bool Granted);

public sealed record DocumentPhotoRequest(DocumentPhotoKind Kind, string ImageBase64);

public sealed record DocumentPhotoDto(Guid Id, DocumentPhotoKind Kind, string ContentType, DateTime UploadedAt);

public sealed record ErasureResultDto(Guid UserId, DateTime AnonymizedAt);

public sealed record RetentionRunDto(int ClientsChecked, int PhotosDeleted);

public sealed record PersonalDataExport(byte[] Content, string FileName);
