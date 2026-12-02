using RentCar.Shared.Auth;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Identity.Domain.Users;

/// <summary>
/// Platform user. Clients have a <see cref="ClientProfile"/>; Operators and Mechanics belong to a
/// rental company (<see cref="PartnerId"/>); Admins belong to the platform.
/// </summary>
public sealed class User : AggregateRoot
{
    private readonly List<RefreshToken> _refreshTokens = [];

    private User()
    {
        // EF Core
    }

    private User(string email, string firstName, string lastName, UserRole role, Guid? partnerId)
    {
        Email = NormalizeEmail(email);
        FirstName = firstName.Trim();
        LastName = lastName.Trim();
        Role = role;
        PartnerId = partnerId;
        IsActive = true;
    }

    public string Email { get; private set; } = null!;

    public string PasswordHash { get; private set; } = string.Empty;

    public string FirstName { get; private set; } = null!;

    public string LastName { get; private set; } = null!;

    public UserRole Role { get; private set; }

    /// <summary>Company of an Operator or Mechanic (Partners module, referenced by id).</summary>
    public Guid? PartnerId { get; private set; }

    public bool IsActive { get; private set; }

    public DateTime? LastLoginAt { get; private set; }

    /// <summary>Language of the notifications: "ro" (default), "ru" or "en".</summary>
    public string PreferredLanguage { get; private set; } = "ro";

    public static readonly IReadOnlyList<string> SupportedLanguages = ["ro", "ru", "en"];

    public ClientProfile? ClientProfile { get; private set; }

    public Result SetPreferredLanguage(string language)
    {
        var normalized = language.Trim().ToLowerInvariant();
        if (!SupportedLanguages.Contains(normalized))
        {
            return Error.Validation("Identity.UnsupportedLanguage", $"Supported languages: {string.Join(", ", SupportedLanguages)}.");
        }

        PreferredLanguage = normalized;
        return Result.Success();
    }

    public IReadOnlyCollection<RefreshToken> RefreshTokens => _refreshTokens.AsReadOnly();

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static User RegisterClient(string email, string firstName, string lastName, ClientProfileDetails profile, DateTime utcNow)
    {
        var user = new User(email, firstName, lastName, UserRole.Client, partnerId: null)
        {
            ClientProfile = new ClientProfile(profile)
        };

        user.Raise(new UserRegisteredDomainEvent(user.Id, user.Email, user.Role, null, utcNow));
        return user;
    }

    public static Result<User> CreateStaff(string email, string firstName, string lastName, UserRole role, Guid? partnerId, DateTime utcNow)
    {
        switch (role)
        {
            case UserRole.Client:
                return UserErrors.StaffRoleRequired;
            case UserRole.Operator or UserRole.Mechanic when partnerId is null:
                return UserErrors.PartnerRequired(role);
            case UserRole.Admin when partnerId is not null:
                return UserErrors.PartnerNotAllowed(role);
        }

        var user = new User(email, firstName, lastName, role, partnerId);
        user.Raise(new UserRegisteredDomainEvent(user.Id, user.Email, role, partnerId, utcNow));
        return user;
    }

    public void SetPasswordHash(string passwordHash) => PasswordHash = passwordHash;

    public void RecordLogin(DateTime utcNow) => LastLoginAt = utcNow;

    // ---- Client profile ----

    public Result UpdateClientProfile(string firstName, string lastName, ClientProfileDetails details)
    {
        if (ClientProfile is null)
        {
            return UserErrors.NotAClient;
        }

        FirstName = firstName.Trim();
        LastName = lastName.Trim();
        ClientProfile.Update(details);
        return Result.Success();
    }

    public Result ApproveDocuments(Guid operatorId, DateTime utcNow) =>
        SetVerification(VerificationStatus.Approved, operatorId, null, utcNow);

    public Result RejectDocuments(Guid operatorId, string reason, DateTime utcNow) =>
        SetVerification(VerificationStatus.Rejected, operatorId, reason.Trim(), utcNow);

    public Result Blacklist(Guid adminId, string reason, DateTime utcNow)
    {
        if (ClientProfile is null)
        {
            return UserErrors.NotAClient;
        }

        if (ClientProfile.IsBlacklisted)
        {
            return UserErrors.AlreadyBlacklisted;
        }

        ClientProfile.AddToBlacklist(reason.Trim(), adminId, utcNow);
        Raise(new ClientBlacklistChangedDomainEvent(Id, true, reason.Trim(), utcNow));
        return Result.Success();
    }

    public Result RemoveFromBlacklist(DateTime utcNow)
    {
        if (ClientProfile is null)
        {
            return UserErrors.NotAClient;
        }

        if (!ClientProfile.IsBlacklisted)
        {
            return UserErrors.NotBlacklisted;
        }

        ClientProfile.RemoveFromBlacklist();
        Raise(new ClientBlacklistChangedDomainEvent(Id, false, null, utcNow));
        return Result.Success();
    }

    // ---- Loyalty & corporate ----

    /// <returns>The points awarded (0 for non-clients).</returns>
    public int AwardLoyaltyPoints(decimal amountPaid, LoyaltyProgram program)
    {
        if (ClientProfile is null)
        {
            return 0;
        }

        var points = program.PointsFor(amountPaid);
        ClientProfile.AddLoyaltyPoints(points, program);
        return points;
    }

    /// <summary>Links the client to a corporate account (null unlinks).</summary>
    public Result SetCorporateAccount(Guid? corporateAccountId)
    {
        if (ClientProfile is null)
        {
            return UserErrors.NotAClient;
        }

        ClientProfile.SetCorporateAccount(corporateAccountId);
        return Result.Success();
    }

    // ---- Sign-in security: lockout, password change, two-factor authentication ----

    public int AccessFailedCount { get; private set; }

    public DateTime? LockoutEndUtc { get; private set; }

    public DateTime? PasswordChangedAt { get; private set; }

    public bool TwoFactorEnabled { get; private set; }

    /// <summary>TOTP secret, encrypted by the application (Data Protection); null when 2FA is off.</summary>
    public string? TwoFactorSecret { get; private set; }

    /// <summary>Secret shown during setup, until the first code confirms it.</summary>
    public string? PendingTwoFactorSecret { get; private set; }

    /// <summary>Last accepted TOTP time step: a code cannot be used twice.</summary>
    public long LastTotpTimeStep { get; private set; }

    /// <summary>SHA-256 hashes of the unused recovery codes.</summary>
    public List<string> RecoveryCodeHashes { get; private set; } = [];

    public bool IsLockedOut(DateTime utcNow) => LockoutEndUtc is { } end && end > utcNow;

    /// <returns>True when this failure locked the account.</returns>
    public bool RegisterFailedSignIn(DateTime utcNow, int maxAttempts, TimeSpan lockout)
    {
        AccessFailedCount++;
        if (AccessFailedCount < maxAttempts) return false;

        LockoutEndUtc = utcNow + lockout;
        AccessFailedCount = 0;
        return true;
    }

    public void RegisterSuccessfulSignIn(DateTime utcNow)
    {
        AccessFailedCount = 0;
        LockoutEndUtc = null;
        LastLoginAt = utcNow;
    }

    /// <summary>New password: every session (refresh token) is revoked.</summary>
    public void ChangePassword(string passwordHash, DateTime utcNow)
    {
        PasswordHash = passwordHash;
        PasswordChangedAt = utcNow;
        RevokeAllRefreshTokens(utcNow);
    }

    public void BeginTwoFactorSetup(string protectedSecret) => PendingTwoFactorSecret = protectedSecret;

    public Result EnableTwoFactor(long timeStep, IReadOnlyList<string> recoveryCodeHashes)
    {
        if (PendingTwoFactorSecret is null) return UserErrors.TwoFactorSetupNotStarted;

        TwoFactorSecret = PendingTwoFactorSecret;
        PendingTwoFactorSecret = null;
        TwoFactorEnabled = true;
        LastTotpTimeStep = timeStep;
        RecoveryCodeHashes = recoveryCodeHashes.ToList();
        return Result.Success();
    }

    public void DisableTwoFactor()
    {
        TwoFactorEnabled = false;
        TwoFactorSecret = null;
        PendingTwoFactorSecret = null;
        RecoveryCodeHashes = [];
    }

    // ---- Administration (Admin only; recorded in the audit journal) ----

    /// <summary>The account can no longer sign in; its sessions (refresh tokens) end now.</summary>
    public Result Deactivate(DateTime utcNow)
    {
        if (!IsActive) return Admin.AdminErrors.AlreadyInactive;
        IsActive = false;
        RevokeAllRefreshTokens(utcNow);
        return Result.Success();
    }

    public Result Activate()
    {
        if (IsAnonymized) return Admin.AdminErrors.Anonymized;
        if (IsActive) return Admin.AdminErrors.AlreadyActive;
        IsActive = true;
        return Result.Success();
    }

    /// <summary>Ends a lockout after too many failed sign-ins (and forgets the failed attempts).</summary>
    public void Unlock()
    {
        AccessFailedCount = 0;
        LockoutEndUtc = null;
    }

    /// <summary>
    /// The user lost the authenticator: 2FA is removed and every session ends. A role that requires 2FA (Admin, Operator)
    /// is asked to set it up again at the next sign-in.
    /// </summary>
    public Result ResetTwoFactor(DateTime utcNow)
    {
        if (!TwoFactorEnabled && PendingTwoFactorSecret is null) return Admin.AdminErrors.TwoFactorNotEnabled;
        DisableTwoFactor();
        LastTotpTimeStep = 0;
        RevokeAllRefreshTokens(utcNow);
        return Result.Success();
    }

    /// <summary>Accepts a TOTP code's time step once (replay protection).</summary>
    public bool AcceptTotpStep(long timeStep)
    {
        if (timeStep <= LastTotpTimeStep) return false;
        LastTotpTimeStep = timeStep;
        return true;
    }

    /// <summary>Uses (and burns) a recovery code.</summary>
    public bool UseRecoveryCode(string codeHash) => RecoveryCodeHashes.Remove(codeHash);

    // ---- Privacy: consents, identity document photos, erasure ----

    private readonly List<ConsentRecord> _consents = [];
    private readonly List<DocumentPhoto> _documentPhotos = [];

    public IReadOnlyList<ConsentRecord> Consents => _consents;

    public IReadOnlyList<DocumentPhoto> DocumentPhotos => _documentPhotos;

    public DateTime? AnonymizedAt { get; private set; }

    public bool IsAnonymized => AnonymizedAt is not null;

    public void RecordConsent(ConsentType type, string version, bool granted, DateTime utcNow, string? ipAddress) =>
        _consents.Add(new ConsentRecord(type, version, granted, utcNow, ipAddress));

    /// <summary>The latest decision per consent type.</summary>
    public IReadOnlyList<ConsentRecord> CurrentConsents() =>
        _consents.GroupBy(c => c.Type).Select(g => g.OrderBy(c => c.RecordedAt).Last()).OrderBy(c => c.Type).ToList(); // stable: the later decision wins a tie

    public bool HasConsent(ConsentType type) => CurrentConsents().FirstOrDefault(c => c.Type == type)?.Granted == true;

    public DocumentPhoto AddDocumentPhoto(DocumentPhotoKind kind, string storageKey, string contentType, DateTime utcNow)
    {
        var photo = new DocumentPhoto(kind, storageKey, contentType, utcNow);
        _documentPhotos.Add(photo);
        return photo;
    }

    /// <summary>Removes the photos (retention, erasure); returns their storage keys, for the file storage.</summary>
    public IReadOnlyList<string> RemoveDocumentPhotos()
    {
        var keys = _documentPhotos.Select(p => p.StorageKey).ToList();
        _documentPhotos.Clear();
        return keys;
    }

    /// <summary>
    /// Erasure (right to be forgotten): the account is closed and every personal datum replaced; the id stays, so the
    /// financial records kept by law (invoices, payments, signed contracts) still point to a (now anonymous) client.
    /// Other modules anonymise their data on <see cref="CustomerErasedIntegrationEvent"/>.
    /// </summary>
    /// <returns>Storage keys of the files to delete.</returns>
    public Result<IReadOnlyList<string>> Anonymize(DateTime utcNow)
    {
        if (IsAnonymized) return UserErrors.AlreadyAnonymized;

        var tag = Id.ToString("N")[..12];
        Email = $"erased-{tag}@anonymized.invalid";
        FirstName = "Anonim";
        LastName = tag;
        PasswordHash = string.Empty;
        IsActive = false;
        DisableTwoFactor();
        RevokeAllRefreshTokens(utcNow);
        ClientProfile?.Anonymize(tag);
        foreach (var consent in _consents) consent.ForgetIp();
        _consents.Add(new ConsentRecord(ConsentType.Marketing, "erasure", false, utcNow, null));
        var files = RemoveDocumentPhotos();
        AnonymizedAt = utcNow;

        Raise(new CustomerErasedIntegrationEvent(Id, utcNow));
        return Result.Success(files);
    }

    // ---- Refresh tokens (rotation with reuse detection) ----

    public RefreshToken IssueRefreshToken(string tokenHash, DateTime expiresAt, DateTime utcNow)
    {
        _refreshTokens.RemoveAll(t => t.ExpiresAt <= utcNow);

        var token = new RefreshToken(Id, tokenHash, expiresAt);
        _refreshTokens.Add(token);
        return token;
    }

    /// <summary>
    /// Exchanges an active refresh token for a new one. Presenting an already revoked token means it
    /// was stolen or replayed: every session of the user is revoked.
    /// </summary>
    public Result RotateRefreshToken(string presentedHash, string newHash, DateTime newExpiresAt, DateTime utcNow)
    {
        var current = _refreshTokens.FirstOrDefault(t => t.TokenHash == presentedHash);
        if (current is null)
        {
            return UserErrors.InvalidRefreshToken;
        }

        if (current.IsRevoked)
        {
            RevokeAllRefreshTokens(utcNow);
            return UserErrors.RefreshTokenReused;
        }

        if (!current.IsActive(utcNow) || !IsActive)
        {
            return UserErrors.InvalidRefreshToken;
        }

        current.Revoke(utcNow, newHash);
        IssueRefreshToken(newHash, newExpiresAt, utcNow);
        return Result.Success();
    }

    public void RevokeRefreshToken(string tokenHash, DateTime utcNow) =>
        _refreshTokens.FirstOrDefault(t => t.TokenHash == tokenHash)?.Revoke(utcNow);

    public void RevokeAllRefreshTokens(DateTime utcNow)
    {
        foreach (var token in _refreshTokens.Where(t => !t.IsRevoked))
        {
            token.Revoke(utcNow);
        }
    }

    private Result SetVerification(VerificationStatus status, Guid operatorId, string? note, DateTime utcNow)
    {
        if (ClientProfile is null)
        {
            return UserErrors.NotAClient;
        }

        ClientProfile.SetVerification(status, operatorId, note, utcNow);
        Raise(new ClientDocumentsVerifiedDomainEvent(Id, status, note, operatorId, utcNow));
        return Result.Success();
    }
}
