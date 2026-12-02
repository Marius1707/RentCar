using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Results;
using RentCar.Shared.Security;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Identity.Application;

public interface IAuthService
{
    /// <summary>Self-registration of a client, with the consents (terms and data processing required, marketing optional).</summary>
    Task<Result<UserDto>> RegisterClientAsync(RegisterClientRequest request, CancellationToken cancellationToken = default);

    /// <summary>Password step. Returns the tokens, or the 2FA step that follows (code, or forced setup for Admin / Operator).</summary>
    Task<Result<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);

    /// <summary>Second step: the authenticator code (or a recovery code).</summary>
    Task<Result<LoginResponse>> LoginWithTwoFactorAsync(TwoFactorLoginRequest request, CancellationToken cancellationToken = default);

    /// <summary>Forced setup at sign-in: the first code of the newly added authenticator enables 2FA; returns tokens + recovery codes.</summary>
    Task<Result<LoginResponse>> CompleteTwoFactorSetupAsync(TwoFactorLoginRequest request, CancellationToken cancellationToken = default);

    Task<Result<AuthTokensResponse>> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default);

    Task<Result> LogoutAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default);
}

internal sealed class AuthService(
    IUserRepository users,
    IPasswordHasher<User> passwordHasher,
    IJwtTokenService tokens,
    ITwoFactorProtector twoFactor,
    IRequestOrigin origin,
    IOptions<IdentitySecurityOptions> securityOptions,
    IOptions<IdentityPrivacyOptions> privacyOptions,
    TimeProvider timeProvider,
    IValidator<RegisterClientRequest> registerValidator,
    IValidator<LoginRequest> loginValidator) : IAuthService
{
    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    private IdentitySecurityOptions Security => securityOptions.Value;

    public async Task<Result<UserDto>> RegisterClientAsync(RegisterClientRequest request, CancellationToken cancellationToken = default)
    {
        if (await registerValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        var email = User.NormalizeEmail(request.Email);
        if (await users.EmailExistsAsync(email, cancellationToken))
        {
            return UserErrors.DuplicateEmail(email);
        }

        if (await users.IdnpExistsAsync(request.Idnp.Trim(), null, cancellationToken))
        {
            return UserErrors.DuplicateIdnp;
        }

        var user = User.RegisterClient(email, request.FirstName, request.LastName, request.ToDetails(), UtcNow);
        user.SetPasswordHash(passwordHasher.HashPassword(user, request.Password));

        var privacy = privacyOptions.Value;
        user.RecordConsent(ConsentType.Terms, privacy.TermsVersion, true, UtcNow, origin.IpAddress);
        user.RecordConsent(ConsentType.DataProcessing, privacy.DataProcessingVersion, true, UtcNow, origin.IpAddress);
        user.RecordConsent(ConsentType.Marketing, privacy.MarketingVersion, request.AcceptMarketing, UtcNow, origin.IpAddress);
        users.Add(user);

        var saved = await users.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : user.ToDto();
    }

    public async Task<Result<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        if (await loginValidator.ValidateToErrorAsync(request, cancellationToken) is not null)
        {
            return UserErrors.InvalidCredentials;
        }

        var user = await users.GetByEmailAsync(User.NormalizeEmail(request.Email), cancellationToken);
        if (user is null || !user.IsActive || user.PasswordHash.Length == 0)
        {
            return UserErrors.InvalidCredentials;
        }

        if (user.IsLockedOut(UtcNow))
        {
            return UserErrors.LockedOut(user.LockoutEndUtc!.Value);
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            return await FailedAsync(user, cancellationToken);
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.SetPasswordHash(passwordHasher.HashPassword(user, request.Password));
        }

        var stepLifetime = TimeSpan.FromMinutes(Security.TwoFactorLoginTokenMinutes);
        if (user.TwoFactorEnabled)
        {
            var saved = await users.SaveChangesAsync(cancellationToken);
            return saved.IsFailure
                ? saved.Error
                : new LoginResponse(null, null, null, null, null, TwoFactorRequired: true, TwoFactorToken: twoFactor.CreateToken(user.Id, TwoFactorTokenPurpose.Login, stepLifetime));
        }

        if (Security.RequiresTwoFactor(user.Role))
        {
            // Mandatory for this role: the account cannot be used until an authenticator is added.
            var secret = Totp.GenerateSecret();
            user.BeginTwoFactorSetup(twoFactor.ProtectSecret(secret));
            var saved = await users.SaveChangesAsync(cancellationToken);
            return saved.IsFailure
                ? saved.Error
                : new LoginResponse(null, null, null, null, null, TwoFactorSetupRequired: true,
                    TwoFactorToken: twoFactor.CreateToken(user.Id, TwoFactorTokenPurpose.Setup, stepLifetime),
                    TwoFactorSetup: SetupDto(user, secret));
        }

        return await SignInAsync(user, null, cancellationToken);
    }

    public async Task<Result<LoginResponse>> LoginWithTwoFactorAsync(TwoFactorLoginRequest request, CancellationToken cancellationToken = default)
    {
        var user = await UserOfTokenAsync(request.TwoFactorToken, TwoFactorTokenPurpose.Login, cancellationToken);
        if (user is null || !user.TwoFactorEnabled || user.TwoFactorSecret is null) return UserErrors.InvalidTwoFactorToken;
        if (user.IsLockedOut(UtcNow)) return UserErrors.LockedOut(user.LockoutEndUtc!.Value);

        var step = Totp.Verify(twoFactor.UnprotectSecret(user.TwoFactorSecret), request.Code, UtcNow);
        var accepted = step is { } s ? user.AcceptTotpStep(s) : user.UseRecoveryCode(HashRecoveryCode(request.Code));
        return accepted ? await SignInAsync(user, null, cancellationToken) : await FailedAsync(user, cancellationToken, UserErrors.InvalidTwoFactorCode);
    }

    public async Task<Result<LoginResponse>> CompleteTwoFactorSetupAsync(TwoFactorLoginRequest request, CancellationToken cancellationToken = default)
    {
        var user = await UserOfTokenAsync(request.TwoFactorToken, TwoFactorTokenPurpose.Setup, cancellationToken);
        if (user is null || user.PendingTwoFactorSecret is null) return UserErrors.InvalidTwoFactorToken;
        if (user.IsLockedOut(UtcNow)) return UserErrors.LockedOut(user.LockoutEndUtc!.Value);

        if (Totp.Verify(twoFactor.UnprotectSecret(user.PendingTwoFactorSecret), request.Code, UtcNow) is not { } step)
        {
            return await FailedAsync(user, cancellationToken, UserErrors.InvalidTwoFactorCode);
        }

        var codes = NewRecoveryCodes(Security.RecoveryCodeCount);
        var enabled = user.EnableTwoFactor(step, codes.Select(HashRecoveryCode).ToList());
        return enabled.IsFailure ? enabled.Error : await SignInAsync(user, codes, cancellationToken);
    }

    public async Task<Result<AuthTokensResponse>> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return UserErrors.InvalidRefreshToken;
        }

        var presentedHash = tokens.HashRefreshToken(request.RefreshToken);
        var user = await users.GetByRefreshTokenHashAsync(presentedHash, cancellationToken);
        if (user is null)
        {
            return UserErrors.InvalidRefreshToken;
        }

        var newToken = tokens.CreateRefreshToken();
        var rotated = user.RotateRefreshToken(presentedHash, newToken.TokenHash, newToken.ExpiresAt, UtcNow);

        // Persist even on failure: a reused token revokes all sessions of the user.
        var saved = await users.SaveChangesAsync(cancellationToken);
        if (rotated.IsFailure)
        {
            return rotated.Error;
        }

        return saved.IsFailure ? saved.Error : CreateResponse(user, newToken);
    }

    public async Task<Result> LogoutAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return Result.Success();
        }

        var hash = tokens.HashRefreshToken(request.RefreshToken);
        var user = await users.GetByRefreshTokenHashAsync(hash, cancellationToken);
        if (user is null)
        {
            return Result.Success(); // idempotent, and does not reveal whether the token existed
        }

        user.RevokeRefreshToken(hash, UtcNow);
        return await users.SaveChangesAsync(cancellationToken);
    }

    // ---------------- Helpers (shared with AccountSecurityService) ----------------

    internal TwoFactorSetupDto SetupDto(User user, string secret) =>
        new(secret, Totp.OtpAuthUri(Security.TwoFactorIssuer, user.Email, secret), Security.TwoFactorIssuer, user.Email);

    /// <summary>Recovery codes "XXXX-XXXX" (Base32 alphabet, no ambiguous characters needed by the user).</summary>
    internal static IReadOnlyList<string> NewRecoveryCodes(int count) =>
        Enumerable.Range(0, count).Select(_ =>
        {
            var raw = Totp.Base32Encode(RandomNumberGenerator.GetBytes(5));
            return $"{raw[..4]}-{raw[4..8]}";
        }).ToList();

    internal static string HashRecoveryCode(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Replace("-", string.Empty).Replace(" ", string.Empty).ToUpperInvariant())));

    private async Task<User?> UserOfTokenAsync(string token, TwoFactorTokenPurpose purpose, CancellationToken ct) =>
        twoFactor.ReadToken(token, purpose) is { } userId && await users.GetByIdAsync(userId, ct) is { IsActive: true } user ? user : null;

    /// <summary>A failed password or code: counted; the account is locked after <c>MaxFailedAttempts</c>.</summary>
    private async Task<Result<LoginResponse>> FailedAsync(User user, CancellationToken ct, Error? error = null)
    {
        var locked = user.RegisterFailedSignIn(UtcNow, Security.MaxFailedAttempts, TimeSpan.FromMinutes(Security.LockoutMinutes));
        await users.SaveChangesAsync(ct);
        return locked ? UserErrors.LockedOut(user.LockoutEndUtc!.Value) : error ?? UserErrors.InvalidCredentials;
    }

    private async Task<Result<LoginResponse>> SignInAsync(User user, IReadOnlyList<string>? recoveryCodes, CancellationToken ct)
    {
        user.RegisterSuccessfulSignIn(UtcNow);
        var refreshToken = tokens.CreateRefreshToken();
        user.IssueRefreshToken(refreshToken.TokenHash, refreshToken.ExpiresAt, UtcNow);

        var saved = await users.SaveChangesAsync(ct);
        return saved.IsFailure ? saved.Error : LoginResponse.From(CreateResponse(user, refreshToken), recoveryCodes);
    }

    private AuthTokensResponse CreateResponse(User user, IssuedRefreshToken refreshToken)
    {
        var accessToken = tokens.CreateAccessToken(user);
        return new AuthTokensResponse(accessToken.Token, accessToken.ExpiresAt, refreshToken.Token, refreshToken.ExpiresAt, user.ToDto());
    }
}
