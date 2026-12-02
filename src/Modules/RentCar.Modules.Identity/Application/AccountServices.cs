using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Auth;
using RentCar.Shared.Files;
using RentCar.Shared.Results;
using RentCar.Shared.Security;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Identity.Application;

/// <summary>The signed-in user's security: two-factor authentication and password.</summary>
public interface IAccountSecurityService
{
    /// <summary>Starts (or restarts) the setup: a new secret to add to the authenticator app.</summary>
    Task<Result<TwoFactorSetupDto>> BeginTwoFactorSetupAsync(CancellationToken ct = default);

    /// <summary>The first code of the app confirms the setup; returns the recovery codes (shown once).</summary>
    Task<Result<RecoveryCodesDto>> EnableTwoFactorAsync(TwoFactorCodeRequest request, CancellationToken ct = default);

    /// <summary>Turns 2FA off (needs a current code); refused for the roles that must use it.</summary>
    Task<Result> DisableTwoFactorAsync(TwoFactorCodeRequest request, CancellationToken ct = default);

    /// <summary>New recovery codes (the old ones stop working); needs a current code.</summary>
    Task<Result<RecoveryCodesDto>> RegenerateRecoveryCodesAsync(TwoFactorCodeRequest request, CancellationToken ct = default);

    /// <summary>Changes the password; every other session is signed out.</summary>
    Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default);
}

internal sealed class AccountSecurityService(
    IUserRepository users,
    ICurrentUser currentUser,
    IPasswordHasher<User> passwordHasher,
    ITwoFactorProtector twoFactor,
    IOptions<IdentitySecurityOptions> options,
    TimeProvider timeProvider,
    IValidator<ChangePasswordRequest> passwordValidator) : IAccountSecurityService
{
    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<TwoFactorSetupDto>> BeginTwoFactorSetupAsync(CancellationToken ct = default)
    {
        if (await MeAsync(ct) is not { } user) return UserErrors.Unauthenticated;
        if (user.TwoFactorEnabled) return UserErrors.TwoFactorAlreadyEnabled;

        var secret = Totp.GenerateSecret();
        user.BeginTwoFactorSetup(twoFactor.ProtectSecret(secret));
        var saved = await users.SaveChangesAsync(ct);
        var o = options.Value;
        return saved.IsFailure ? saved.Error : new TwoFactorSetupDto(secret, Totp.OtpAuthUri(o.TwoFactorIssuer, user.Email, secret), o.TwoFactorIssuer, user.Email);
    }

    public async Task<Result<RecoveryCodesDto>> EnableTwoFactorAsync(TwoFactorCodeRequest request, CancellationToken ct = default)
    {
        if (await MeAsync(ct) is not { } user) return UserErrors.Unauthenticated;
        if (user.TwoFactorEnabled) return UserErrors.TwoFactorAlreadyEnabled;
        if (user.PendingTwoFactorSecret is null) return UserErrors.TwoFactorSetupNotStarted;
        if (Totp.Verify(twoFactor.UnprotectSecret(user.PendingTwoFactorSecret), request.Code, UtcNow) is not { } step) return UserErrors.InvalidTwoFactorCode;

        var codes = AuthService.NewRecoveryCodes(options.Value.RecoveryCodeCount);
        var enabled = user.EnableTwoFactor(step, codes.Select(AuthService.HashRecoveryCode).ToList());
        if (enabled.IsFailure) return enabled.Error;

        var saved = await users.SaveChangesAsync(ct);
        return saved.IsFailure ? saved.Error : new RecoveryCodesDto(codes);
    }

    public async Task<Result> DisableTwoFactorAsync(TwoFactorCodeRequest request, CancellationToken ct = default)
    {
        if (await MeAsync(ct) is not { } user) return UserErrors.Unauthenticated;
        if (options.Value.RequiresTwoFactor(user.Role)) return UserErrors.TwoFactorRequired;
        if (!CurrentCodeIsValid(user, request.Code)) return UserErrors.InvalidTwoFactorCode;

        user.DisableTwoFactor();
        return await users.SaveChangesAsync(ct);
    }

    public async Task<Result<RecoveryCodesDto>> RegenerateRecoveryCodesAsync(TwoFactorCodeRequest request, CancellationToken ct = default)
    {
        if (await MeAsync(ct) is not { } user) return UserErrors.Unauthenticated;
        if (!CurrentCodeIsValid(user, request.Code)) return UserErrors.InvalidTwoFactorCode;

        var codes = AuthService.NewRecoveryCodes(options.Value.RecoveryCodeCount);
        user.EnableTwoFactor(user.LastTotpTimeStep, codes.Select(AuthService.HashRecoveryCode).ToList());
        var saved = await users.SaveChangesAsync(ct);
        return saved.IsFailure ? saved.Error : new RecoveryCodesDto(codes);
    }

    public async Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default)
    {
        if (await passwordValidator.ValidateToErrorAsync(request, ct) is { } error) return error;
        if (await MeAsync(ct) is not { } user) return UserErrors.Unauthenticated;
        if (!IdentityRules.DoesNotContainEmailName(user.Email, request.NewPassword))
        {
            return Error.Validation("Identity.WeakPassword", "The password must not contain the e-mail name.");
        }

        if (passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
        {
            return UserErrors.WrongPassword;
        }

        user.ChangePassword(passwordHasher.HashPassword(user, request.NewPassword), UtcNow);
        return await users.SaveChangesAsync(ct);
    }

    private bool CurrentCodeIsValid(User user, string code)
    {
        if (!user.TwoFactorEnabled || user.TwoFactorSecret is null) return false;
        return Totp.Verify(twoFactor.UnprotectSecret(user.TwoFactorSecret), code, UtcNow) is { } step && user.AcceptTotpStep(step);
    }

    private async Task<User?> MeAsync(CancellationToken ct) => currentUser.UserId is { } id ? await users.GetByIdAsync(id, ct) : null;
}

/// <summary>GDPR / Law no. 133: consents, identity document photos, data export, erasure.</summary>
public interface IPrivacyService
{
    Task<Result<IReadOnlyList<ConsentDto>>> GetMyConsentsAsync(CancellationToken ct = default);

    Task<Result<IReadOnlyList<ConsentDto>>> SetMarketingConsentAsync(MarketingConsentRequest request, CancellationToken ct = default);

    Task<Result<DocumentPhotoDto>> UploadDocumentPhotoAsync(DocumentPhotoRequest request, CancellationToken ct = default);

    /// <summary>The photos of a client: the client himself, or staff reviewing his documents.</summary>
    Task<Result<IReadOnlyList<DocumentPhotoDto>>> ListDocumentPhotosAsync(Guid? clientId, CancellationToken ct = default);

    Task<Result<(byte[] Content, string ContentType)>> GetDocumentPhotoAsync(Guid clientId, Guid photoId, CancellationToken ct = default);

    /// <summary>ZIP with one JSON per module (+ the document photos): the signed-in client, or any client for an Admin.</summary>
    Task<Result<PersonalDataExport>> ExportAsync(Guid? clientId, CancellationToken ct = default);

    /// <summary>Right to erasure: the signed-in client, or any client for an Admin. Refused while a booking is open.</summary>
    Task<Result<ErasureResultDto>> EraseAsync(Guid? clientId, CancellationToken ct = default);
}

internal sealed class PrivacyService(
    IUserRepository users,
    ICurrentUser currentUser,
    IFileStorage files,
    IEnumerable<IPersonalDataExporter> exporters,
    ICustomerBookingActivity bookings,
    IRequestOrigin origin,
    IIdentityAdminRepository requests,
    IOptions<IdentityPrivacyOptions> options,
    TimeProvider timeProvider,
    IValidator<DocumentPhotoRequest> photoValidator,
    ILogger<PrivacyService> logger) : IPrivacyService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<ConsentDto>>> GetMyConsentsAsync(CancellationToken ct = default) =>
        await MeAsync(ct) is { } user ? Result.Success(Consents(user)) : UserErrors.Unauthenticated;

    public async Task<Result<IReadOnlyList<ConsentDto>>> SetMarketingConsentAsync(MarketingConsentRequest request, CancellationToken ct = default)
    {
        if (await MeAsync(ct) is not { } user) return UserErrors.Unauthenticated;
        user.RecordConsent(ConsentType.Marketing, options.Value.MarketingVersion, request.Granted, UtcNow, origin.IpAddress);
        var saved = await users.SaveChangesAsync(ct);
        return saved.IsFailure ? saved.Error : Result.Success(Consents(user));
    }

    public async Task<Result<DocumentPhotoDto>> UploadDocumentPhotoAsync(DocumentPhotoRequest request, CancellationToken ct = default)
    {
        if (await photoValidator.ValidateToErrorAsync(request, ct) is { } error) return error;
        if (await MeAsync(ct) is not { ClientProfile: not null } user) return UserErrors.NotAClient;
        if (Decode(request.ImageBase64, options.Value.MaxDocumentPhotoKb) is not { } image) return UserErrors.InvalidPhoto;

        var key = (await files.SaveAsync($"identity/{user.Id:N}", $"{request.Kind}{image.Extension}", image.ContentType, image.Content, ct)).Key;
        var photo = user.AddDocumentPhoto(request.Kind, key, image.ContentType, UtcNow);
        var saved = await users.SaveChangesAsync(ct);
        return saved.IsFailure ? saved.Error : ToDto(photo);
    }

    public async Task<Result<IReadOnlyList<DocumentPhotoDto>>> ListDocumentPhotosAsync(Guid? clientId, CancellationToken ct = default)
    {
        var target = await TargetAsync(clientId, staffMayRead: true, ct);
        return target.IsFailure ? target.Error : target.Value.DocumentPhotos.Select(ToDto).ToList();
    }

    public async Task<Result<(byte[] Content, string ContentType)>> GetDocumentPhotoAsync(Guid clientId, Guid photoId, CancellationToken ct = default)
    {
        var target = await TargetAsync(clientId, staffMayRead: true, ct);
        if (target.IsFailure) return target.Error;
        if (target.Value.DocumentPhotos.FirstOrDefault(p => p.Id == photoId) is not { } photo) return UserErrors.PhotoNotFound(photoId);
        var content = await files.ReadAsync(photo.StorageKey, ct);
        return content is null ? UserErrors.PhotoNotFound(photoId) : (content, photo.ContentType);
    }

    public async Task<Result<PersonalDataExport>> ExportAsync(Guid? clientId, CancellationToken ct = default)
    {
        var target = await TargetAsync(clientId, staffMayRead: false, ct);
        if (target.IsFailure) return target.Error;
        var user = target.Value;

        using var buffer = new MemoryStream();
        var sections = new List<string>();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var exporter in exporters.OrderBy(e => e.Section))
            {
                var data = await exporter.ExportAsync(user.Id, ct);
                if (data is null) continue;
                await WriteAsync(zip, $"{exporter.Section}.json", JsonSerializer.SerializeToUtf8Bytes(data, Json), ct);
                sections.Add(exporter.Section);
            }

            foreach (var photo in user.DocumentPhotos)
            {
                if (await files.ReadAsync(photo.StorageKey, ct) is { } bytes)
                {
                    await WriteAsync(zip, $"documents/{photo.Kind}-{photo.Id:N}{Path.GetExtension(photo.StorageKey)}", bytes, ct);
                }
            }

            await WriteAsync(zip, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                subject = user.Id,
                generatedAtUtc = UtcNow,
                legalBasis = "GDPR art. 15 și 20; Legea nr. 133/2011 privind protecția datelor cu caracter personal",
                sections,
                documentPhotos = user.DocumentPhotos.Count
            }, Json), ct);
        }

        requests.Add(Domain.Admin.PrivacyRequest.Record(user.Id, Domain.Admin.PrivacyRequestKind.Export, currentUser.UserId, Domain.Admin.PrivacyRequestStatus.Completed,
            $"{sections.Count} secțiuni, {user.DocumentPhotos.Count} poze de acte", UtcNow));
        await requests.SaveChangesAsync(ct);
        logger.LogInformation("Personal data export of {UserId} by {RequestedBy}", user.Id, currentUser.UserId);
        return new PersonalDataExport(buffer.ToArray(), $"rentcar-date-personale-{user.Id:N}.zip");
    }

    public async Task<Result<ErasureResultDto>> EraseAsync(Guid? clientId, CancellationToken ct = default)
    {
        var target = await TargetAsync(clientId, staffMayRead: false, ct);
        if (target.IsFailure) return target.Error;
        var user = target.Value;
        if (user.ClientProfile is null) return UserErrors.NotAClient;

        var activity = (await bookings.GetAsync([user.Id], ct)).FirstOrDefault();
        if (activity?.HasOpenBookings == true) return await RefusedAsync(user, UserErrors.OpenBookings, ct);

        var anonymized = user.Anonymize(UtcNow); // raises CustomerErasedIntegrationEvent (outbox) for the other modules
        if (anonymized.IsFailure) return await RefusedAsync(user, anonymized.Error, ct);
        requests.Add(Domain.Admin.PrivacyRequest.Record(user.Id, Domain.Admin.PrivacyRequestKind.Erasure, currentUser.UserId, Domain.Admin.PrivacyRequestStatus.Completed,
            $"{anonymized.Value.Count} fișiere șterse", UtcNow)); // saved with the anonymization (same DbContext)

        var saved = await users.SaveChangesAsync(ct);
        if (saved.IsFailure) return saved.Error;

        foreach (var key in anonymized.Value) await files.DeleteAsync(key, ct);
        logger.LogInformation("Personal data of {UserId} erased (requested by {RequestedBy})", user.Id, currentUser.UserId);
        return new ErasureResultDto(user.Id, user.AnonymizedAt!.Value);
    }

    /// <summary>A refused erasure is recorded too (the Admin sees why), then the error is returned.</summary>
    private async Task<Error> RefusedAsync(User user, Error error, CancellationToken ct)
    {
        requests.Add(Domain.Admin.PrivacyRequest.Record(user.Id, Domain.Admin.PrivacyRequestKind.Erasure, currentUser.UserId, Domain.Admin.PrivacyRequestStatus.Refused, error.Message, UtcNow));
        await requests.SaveChangesAsync(ct);
        return error;
    }

    private static IReadOnlyList<ConsentDto> Consents(User user) =>
        user.CurrentConsents().Select(c => new ConsentDto(c.Type, c.Version, c.Granted, c.RecordedAt)).ToList();

    private static DocumentPhotoDto ToDto(DocumentPhoto p) => new(p.Id, p.Kind, p.ContentType, p.UploadedAt);

    /// <summary>The client concerned: oneself (null id or own id), staff for reading documents, Admin for export / erasure.</summary>
    private async Task<Result<User>> TargetAsync(Guid? clientId, bool staffMayRead, CancellationToken ct)
    {
        if (currentUser.UserId is not { } me) return UserErrors.Unauthenticated;
        var id = clientId ?? me;
        var allowed = id == me || currentUser.IsAdmin() || (staffMayRead && currentUser.IsInRole(UserRole.Operator));
        if (!allowed) return Error.Forbidden("Identity.Forbidden", "Not allowed for this client.");

        var user = await users.GetByIdAsync(id, ct);
        return user is null ? UserErrors.NotFound(id) : user;
    }

    private async Task<User?> MeAsync(CancellationToken ct) => currentUser.UserId is { } id ? await users.GetByIdAsync(id, ct) : null;

    private static async Task WriteAsync(ZipArchive zip, string name, byte[] content, CancellationToken ct)
    {
        await using var entry = await zip.CreateEntry(name, CompressionLevel.Optimal).OpenAsync(ct);
        await entry.WriteAsync(content, ct);
    }

    private sealed record DecodedImage(byte[] Content, string ContentType, string Extension);

    /// <summary>JPEG / PNG only, checked by their header (a data: URL prefix is accepted).</summary>
    private static DecodedImage? Decode(string base64, int maxKb)
    {
        var comma = base64.IndexOf(',');
        if (base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0) base64 = base64[(comma + 1)..];
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64.Trim());
        }
        catch (FormatException)
        {
            return null;
        }

        if (bytes.Length == 0 || bytes.Length > maxKb * 1024) return null;
        if (bytes is [0xFF, 0xD8, 0xFF, ..]) return new DecodedImage(bytes, "image/jpeg", ".jpg");
        if (bytes is [0x89, 0x50, 0x4E, 0x47, ..]) return new DecodedImage(bytes, "image/png", ".png");
        return null;
    }
}

/// <summary>
/// Retention (Law no. 133: data kept no longer than needed): photos of identity documents are deleted
/// <c>Identity:Privacy:DocumentPhotoRetentionMonths</c> after the client's last rental — or after the upload when the client
/// never rented — and never while a booking is open. Run daily by a job and on demand by an Admin.
/// </summary>
public sealed class DocumentRetentionService(
    IUserRepository users,
    ICustomerBookingActivity bookings,
    IFileStorage files,
    IOptions<IdentityPrivacyOptions> options,
    TimeProvider timeProvider,
    ILogger<DocumentRetentionService> logger)
{
    public async Task<RetentionRunDto> RunAsync(CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = now.AddMonths(-options.Value.DocumentPhotoRetentionMonths);
        var clients = await users.ListClientsWithDocumentPhotosAsync(ct);
        if (clients.Count == 0) return new RetentionRunDto(0, 0);

        var activity = (await bookings.GetAsync(clients.Select(c => c.Id).ToList(), ct)).ToDictionary(a => a.CustomerId);
        var deletedKeys = new List<string>();
        foreach (var client in clients)
        {
            var a = activity.GetValueOrDefault(client.Id);
            if (a?.HasOpenBookings == true) continue;
            var lastUse = a?.LastRentalEndUtc ?? client.DocumentPhotos.Max(p => p.UploadedAt);
            if (lastUse >= cutoff) continue;
            deletedKeys.AddRange(client.RemoveDocumentPhotos());
        }

        if (deletedKeys.Count > 0)
        {
            await users.SaveChangesAsync(ct);
            foreach (var key in deletedKeys) await files.DeleteAsync(key, ct);
            logger.LogInformation("Retention: {Count} identity document photo(s) deleted (older than {Months} months since the last rental).",
                deletedKeys.Count, options.Value.DocumentPhotoRetentionMonths);
        }

        return new RetentionRunDto(clients.Count, deletedKeys.Count);
    }
}

/// <summary>Identity's part of the export: account, client profile, consents, loyalty points.</summary>
internal sealed class IdentityPersonalDataExporter(IUserRepository users) : IPersonalDataExporter
{
    public string Section => "identity";

    public async Task<object?> ExportAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        if (await users.GetByIdAsync(customerId, cancellationToken) is not { } user) return null;
        var loyalty = await users.ListLoyaltyTransactionsAsync(customerId, cancellationToken);
        return new
        {
            account = new { user.Id, user.Email, user.FirstName, user.LastName, role = user.Role.ToString(), user.PreferredLanguage, user.CreatedAt, user.LastLoginAt, user.TwoFactorEnabled },
            profile = user.ClientProfile is { } p
                ? new { p.Phone, p.Idnp, p.DateOfBirth, p.LicenseNumber, p.LicenseCategory, p.LicenseIssuedOn, verification = p.VerificationStatus.ToString(), p.LoyaltyPoints, loyaltyTier = p.LoyaltyTier.ToString(), p.CorporateAccountId, p.IsBlacklisted }
                : null,
            consents = user.Consents.OrderBy(c => c.RecordedAt).Select(c => new { type = c.Type.ToString(), c.Version, c.Granted, c.RecordedAt, c.IpAddress }),
            documentPhotos = user.DocumentPhotos.Select(d => new { d.Id, kind = d.Kind.ToString(), d.UploadedAt }),
            loyaltyTransactions = loyalty.Select(t => new { t.BookingId, t.Points, t.CreatedAt })
        };
    }
}
