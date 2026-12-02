using RentCar.Shared.Domain;

namespace RentCar.Modules.Contracts.Domain;

public enum AddendumKind
{
    /// <summary>Later return time.</summary>
    Extension,

    /// <summary>An extension undone (earlier return time again).</summary>
    ExtensionCancelled,

    VehicleChange
}

public enum AddendumStatus
{
    PendingSignature,
    Signed,

    /// <summary>Made before the contract was signed: the contract itself is signed on the new version.</summary>
    NoSignatureRequired
}

/// <summary>
/// Act adițional: a change of a contract (extension, vehicle change), from version <see cref="FromVersion"/> to
/// <see cref="ToVersion"/>. Built by <see cref="Building.AddendumBuilder"/>; signed separately by the client.
/// </summary>
public sealed class ContractAddendum : BaseEntity
{
    private ContractAddendum()
    {
        // EF Core
    }

    internal ContractAddendum(
        Guid contractId,
        string number,
        int sequence,
        AddendumKind kind,
        string title,
        string description,
        int fromVersion,
        int toVersion,
        IReadOnlyList<ContractDifference> changes,
        decimal priceChange,
        string currency,
        SignatureRequirement requiredSignatures,
        string sourceKey,
        string contentHash,
        DateTime utcNow)
    {
        ContractId = contractId;
        Number = number;
        Sequence = sequence;
        Kind = kind;
        Title = title;
        Description = description;
        FromVersion = fromVersion;
        ToVersion = toVersion;
        Changes = changes;
        PriceChange = priceChange;
        Currency = currency;
        RequiredSignatures = requiredSignatures;
        SourceKey = sourceKey;
        ContentHash = contentHash;
        IssuedAt = utcNow;
        Status = requiredSignatures == SignatureRequirement.None ? AddendumStatus.NoSignatureRequired : AddendumStatus.PendingSignature;
    }

    public Guid ContractId { get; private set; }

    /// <summary>Contract number + "-A" + sequence, e.g. CTR-2026-000001-A01.</summary>
    public string Number { get; private set; } = null!;

    public int Sequence { get; private set; }

    public AddendumKind Kind { get; private set; }

    public string Title { get; private set; } = null!;

    public string Description { get; private set; } = null!;

    public int FromVersion { get; private set; }

    public int ToVersion { get; private set; }

    public IReadOnlyList<ContractDifference> Changes { get; private set; } = [];

    /// <summary>Price difference (negative when an extension is undone).</summary>
    public decimal PriceChange { get; private set; }

    public string Currency { get; private set; } = null!;

    public SignatureRequirement RequiredSignatures { get; private set; }

    public AddendumStatus Status { get; private set; }

    /// <summary>The Booking event that produced it — idempotency key.</summary>
    public string SourceKey { get; private set; } = null!;

    public string ContentHash { get; private set; } = null!;

    public DateTime IssuedAt { get; private set; }

    public DateTime? SignedAt { get; private set; }

    internal void WaiveSignature()
    {
        RequiredSignatures = SignatureRequirement.None;
        Status = AddendumStatus.NoSignatureRequired;
    }

    internal void MarkSigned(DateTime utcNow)
    {
        Status = AddendumStatus.Signed;
        SignedAt = utcNow;
    }
}

/// <summary>
/// A signature of the contract (or of an addendum): when, from which IP / device, on which version and content hash.
/// Handwritten signatures keep the PNG in file storage (key + SHA-256 of the image).
/// </summary>
public sealed class ContractSignature : BaseEntity
{
    private ContractSignature()
    {
        // EF Core
    }

    private ContractSignature(
        Guid contractId,
        Guid? addendumId,
        SignatureMethod method,
        string signerName,
        Guid? signerUserId,
        Guid? recordedBy,
        int version,
        string contentHash,
        DateTime signedAt,
        string? ipAddress,
        string? userAgent)
    {
        ContractId = contractId;
        AddendumId = addendumId;
        Method = method;
        SignerName = signerName;
        SignerUserId = signerUserId;
        RecordedBy = recordedBy;
        Version = version;
        ContentHash = contentHash;
        SignedAt = signedAt;
        IpAddress = Truncate(ipAddress, 64);
        UserAgent = Truncate(userAgent, 300);
    }

    public Guid ContractId { get; private set; }

    public Guid? AddendumId { get; private set; }

    public SignatureMethod Method { get; private set; }

    public string SignerName { get; private set; } = null!;

    public Guid? SignerUserId { get; private set; }

    /// <summary>The user whose session recorded it (the client itself, or the operator at the counter).</summary>
    public Guid? RecordedBy { get; private set; }

    public int Version { get; private set; }

    /// <summary>SHA-256 of the signed content.</summary>
    public string ContentHash { get; private set; } = null!;

    public DateTime SignedAt { get; private set; }

    public string? IpAddress { get; private set; }

    public string? UserAgent { get; private set; }

    public Guid? OtpChallengeId { get; private set; }

    public string? ImageKey { get; private set; }

    public string? ImageSha256 { get; private set; }

    public static ContractSignature ByOtp(
        RentalContract contract, Guid? addendumId, Guid otpChallengeId, Guid? recordedBy, DateTime signedAt, string? ipAddress, string? userAgent) =>
        new(contract.Id, addendumId, SignatureMethod.Otp, contract.Terms.Customer.FullName, contract.CustomerId, recordedBy,
            contract.VersionToSign(addendumId), contract.HashToSign(addendumId), signedAt, ipAddress, userAgent)
        {
            OtpChallengeId = otpChallengeId
        };

    public static ContractSignature Handwritten(
        RentalContract contract, string imageKey, string imageSha256, Guid? recordedBy, DateTime signedAt, string? ipAddress, string? userAgent) =>
        new(contract.Id, null, SignatureMethod.Handwritten, contract.Terms.Customer.FullName, contract.CustomerId, recordedBy,
            contract.CurrentVersion, contract.ContentHash, signedAt, ipAddress, userAgent)
        {
            ImageKey = imageKey,
            ImageSha256 = imageSha256
        };

    private static string? Truncate(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}
