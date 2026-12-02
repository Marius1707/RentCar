using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Signing;
using RentCar.Modules.Contracts.Domain.Templates;
using RentCar.Modules.Contracts.Domain.Versioning;
using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Application;

/// <summary>Bound from <c>Contracts</c>.</summary>
public sealed class ContractsOptions
{
    public const string SectionName = "Contracts";

    public OtpOptions Otp { get; set; } = new();

    /// <summary>Largest accepted drawn-signature PNG.</summary>
    public int MaxSignatureImageKb { get; set; } = 512;

    /// <summary>E-mail the PDF to the client when the contract (or an addendum) is fully signed.</summary>
    public bool EmailWhenSigned { get; set; } = true;
}

public sealed class OtpOptions
{
    public int ValidityMinutes { get; set; } = 10;

    public int MaxAttempts { get; set; } = 3;

    /// <summary>Most codes that can be requested for one contract (all its documents) in <see cref="RequestWindowMinutes"/>.</summary>
    public int MaxRequestsPerWindow { get; set; } = 3;

    public int RequestWindowMinutes { get; set; } = 10;
}

public interface IContractsRepository
{
    Task<RentalContract?> GetAsync(Guid contractId, CancellationToken cancellationToken = default);

    /// <summary>The booking's contract that is not voided (at most one).</summary>
    Task<RentalContract?> GetCurrentForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);

    /// <summary>The booking's newest contract, voided or not.</summary>
    Task<RentalContract?> GetLatestForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<bool> ExistsForConfirmationAsync(Guid bookingId, DateTime confirmedAt, CancellationToken cancellationToken = default);

    void Add(RentalContract contract);

    Task<ContractSequence?> GetSequenceAsync(Guid partnerId, int year, CancellationToken cancellationToken = default);

    void Add(ContractSequence sequence);

    Task<ContractTemplate?> GetTemplateAsync(Guid partnerId, CancellationToken cancellationToken = default);

    void Add(ContractTemplate template);

    /// <summary>The caretaker with every saved version of the contract.</summary>
    Task<ContractHistory> GetHistoryAsync(Guid contractId, CancellationToken cancellationToken = default);

    /// <summary>Persists the snapshots added to the caretaker.</summary>
    void AddVersions(ContractHistory history);

    Task<OtpChallenge?> GetChallengeAsync(Guid challengeId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OtpChallenge>> ListPendingChallengesAsync(Guid contractId, Guid? addendumId, CancellationToken cancellationToken = default);

    /// <summary>When the codes of the contract (any of its documents) were issued since <paramref name="sinceUtc"/>, oldest first.</summary>
    Task<IReadOnlyList<DateTime>> ListChallengeIssueTimesAsync(Guid contractId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    void Add(OtpChallenge challenge);

    // ---- Documents of other modules (IDocumentSigningService) ----

    Task<IReadOnlyList<DateTime>> ListDocumentChallengeIssueTimesAsync(string documentType, Guid documentId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OtpChallenge>> ListPendingDocumentChallengesAsync(string documentType, Guid documentId, CancellationToken cancellationToken = default);

    Task<DocumentSignature?> GetDocumentSignatureAsync(string documentType, Guid documentId, string contentHash, DocumentSignatureMethod method, CancellationToken cancellationToken = default);

    void Add(DocumentSignature signature);

    /// <summary>Commits. Unique-key and concurrency violations come back as Conflict failures.</summary>
    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>6-digit signing codes (random in production, fixed in tests).</summary>
public interface IOtpCodeGenerator
{
    string Generate();
}

internal sealed class RandomOtpCodeGenerator : IOtpCodeGenerator
{
    public string Generate() => System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
}

/// <summary>Contract (with its signature images) → PDF.</summary>
public interface IContractPdfRenderer
{
    byte[] Render(ContractPdfModel model);
}

/// <param name="SignatureImages">Drawn signatures by signature id (PNG bytes).</param>
public sealed record ContractPdfModel(RentalContract Contract, IReadOnlyDictionary<Guid, byte[]> SignatureImages, TimeZoneInfo TimeZone);

/// <summary>Where a request comes from — kept with every signature.</summary>
public sealed record SignatureContext(string? IpAddress, string? UserAgent);

/// <summary>Sliding window: at most N codes per signed subject (a contract, or another module's document) in M minutes.</summary>
internal static class OtpRateLimit
{
    /// <param name="issuedInWindow">Issue times inside the window, oldest first.</param>
    public static Error? Check(IReadOnlyList<DateTime> issuedInWindow, OtpOptions otp)
    {
        if (issuedInWindow.Count < otp.MaxRequestsPerWindow) return null;

        // The next code is possible when the oldest one that keeps the window full leaves it.
        var retryAfter = issuedInWindow[issuedInWindow.Count - otp.MaxRequestsPerWindow] + TimeSpan.FromMinutes(otp.RequestWindowMinutes);
        return ContractErrors.OtpRateLimited(otp.MaxRequestsPerWindow, otp.RequestWindowMinutes, retryAfter);
    }
}

internal static class ContactMasking
{
    /// <summary>ion.popescu@example.md → i*********@example.md</summary>
    public static string Email(string email)
    {
        var at = email.IndexOf('@');
        return at <= 1 ? email : $"{email[0]}{new string('*', at - 1)}{email[at..]}";
    }

    /// <summary>+373 69 123 456 → *********56</summary>
    public static string Phone(string phone)
    {
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        return digits.Length <= 2 ? phone : $"{new string('*', digits.Length - 2)}{digits[^2..]}";
    }
}
