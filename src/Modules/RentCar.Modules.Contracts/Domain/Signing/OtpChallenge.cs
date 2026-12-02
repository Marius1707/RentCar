using System.Security.Cryptography;
using System.Text;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Domain.Signing;

public enum OtpStatus
{
    Pending,
    Verified,
    Expired,

    /// <summary>Too many wrong codes.</summary>
    Locked,

    /// <summary>A newer code was requested, or the document changed after the code was sent.</summary>
    Superseded
}

/// <summary>
/// A 6-digit signing code sent to the client for one document (the contract, or one addendum) at one content
/// hash. Valid for a limited time (default 10 min) and a limited number of tries (default 3). Only a hash of the
/// code is stored.
/// </summary>
public sealed class OtpChallenge : AggregateRoot
{
    private OtpChallenge()
    {
        // EF Core
    }

    private OtpChallenge(Guid? contractId, Guid? addendumId, NotificationChannel channel, string maskedDestination, int version, string contentHash,
        DateTime utcNow, TimeSpan validity, int maxAttempts)
    {
        ContractId = contractId;
        AddendumId = addendumId;
        Channel = channel;
        MaskedDestination = maskedDestination;
        Version = version;
        ContentHash = contentHash;
        IssuedAt = utcNow;
        ExpiresAt = utcNow.Add(validity);
        MaxAttempts = maxAttempts;
        Status = OtpStatus.Pending;
    }

    /// <summary>The contract signed with this code; null for a document of another module.</summary>
    public Guid? ContractId { get; private set; }

    public Guid? AddendumId { get; private set; }

    /// <summary>Document of another module (e.g. "InspectionReport"), signed through <see cref="IDocumentSigningService"/>.</summary>
    public string? DocumentType { get; private set; }

    public Guid? DocumentId { get; private set; }

    public NotificationChannel Channel { get; private set; }

    public string MaskedDestination { get; private set; } = null!;

    /// <summary>Version and hash of the document the code was sent for.</summary>
    public int Version { get; private set; }

    public string ContentHash { get; private set; } = null!;

    public string CodeHash { get; private set; } = null!;

    public DateTime IssuedAt { get; private set; }

    public DateTime ExpiresAt { get; private set; }

    public int Attempts { get; private set; }

    public int MaxAttempts { get; private set; }

    public OtpStatus Status { get; private set; }

    public DateTime? VerifiedAt { get; private set; }

    public int AttemptsLeft => Math.Max(0, MaxAttempts - Attempts);

    public static OtpChallenge Issue(
        Guid contractId, Guid? addendumId, string code, NotificationChannel channel, string maskedDestination, int version, string contentHash,
        DateTime utcNow, TimeSpan validity, int maxAttempts)
    {
        var challenge = new OtpChallenge(contractId, addendumId, channel, maskedDestination, version, contentHash, utcNow, validity, maxAttempts);
        challenge.CodeHash = challenge.HashOf(code);
        return challenge;
    }

    /// <summary>A code for a document of another module (same rules: validity, tries, content hash).</summary>
    public static OtpChallenge IssueForDocument(
        string documentType, Guid documentId, string code, NotificationChannel channel, string maskedDestination, string contentHash,
        DateTime utcNow, TimeSpan validity, int maxAttempts)
    {
        var challenge = new OtpChallenge(null, null, channel, maskedDestination, 1, contentHash, utcNow, validity, maxAttempts)
        {
            DocumentType = documentType,
            DocumentId = documentId
        };
        challenge.CodeHash = challenge.HashOf(code);
        return challenge;
    }

    public bool IsFor(string documentType, Guid documentId) => DocumentType == documentType && DocumentId == documentId;

    /// <summary>
    /// Checks the code against the document's current hash. A wrong code uses up an attempt (the caller must save
    /// the challenge even when this fails); after the last one the challenge is locked.
    /// </summary>
    public Result Verify(string code, string currentContentHash, DateTime utcNow)
    {
        switch (Status)
        {
            case OtpStatus.Verified: return ContractErrors.OtpAlreadyUsed;
            case OtpStatus.Superseded: return ContractErrors.OtpSuperseded;
            case OtpStatus.Locked: return ContractErrors.OtpTooManyAttempts;
            case OtpStatus.Expired: return ContractErrors.OtpExpired;
        }

        if (utcNow >= ExpiresAt)
        {
            Status = OtpStatus.Expired;
            return ContractErrors.OtpExpired;
        }

        if (!string.Equals(currentContentHash, ContentHash, StringComparison.Ordinal))
        {
            Status = OtpStatus.Superseded;
            return ContractErrors.OtpSuperseded;
        }

        var matches = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(HashOf(code.Trim())), Encoding.ASCII.GetBytes(CodeHash));
        if (!matches)
        {
            Attempts++;
            if (Attempts >= MaxAttempts)
            {
                Status = OtpStatus.Locked;
                return ContractErrors.OtpTooManyAttempts;
            }

            return ContractErrors.OtpInvalid(AttemptsLeft);
        }

        Attempts++;
        Status = OtpStatus.Verified;
        VerifiedAt = utcNow;
        return Result.Success();
    }

    /// <summary>A newer code replaces this one.</summary>
    public void Supersede()
    {
        if (Status == OtpStatus.Pending)
        {
            Status = OtpStatus.Superseded;
        }
    }

    private string HashOf(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Id:N}:{code}")));
}
