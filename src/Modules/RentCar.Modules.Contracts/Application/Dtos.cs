using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Signing;
using RentCar.Modules.Contracts.Domain.Templates;
using RentCar.Modules.Contracts.Domain.Versioning;

namespace RentCar.Modules.Contracts.Application;

// ---- Requests ----

/// <param name="AddendumId">Sign an addendum instead of the contract.</param>
public sealed record RequestOtpRequest(NotificationChannel Channel = NotificationChannel.Email, Guid? AddendumId = null);

public sealed record SignWithOtpRequest(Guid ChallengeId, string Code);

/// <param name="ImageBase64">PNG drawn on the screen, base64 (a "data:image/png;base64," prefix is accepted).</param>
public sealed record HandwrittenSignatureRequest(string ImageBase64);

public sealed record ContractTemplateRequest(string Title, string Body, string CorporateClause);

// ---- Responses ----

public sealed record ContractSignatureDto(
    Guid Id,
    Guid? AddendumId,
    SignatureMethod Method,
    string SignerName,
    int Version,
    string ContentHash,
    DateTime SignedAt,
    string? IpAddress,
    string? UserAgent,
    bool HasImage,
    string? ImageSha256);

public sealed record ContractAddendumDto(
    Guid Id,
    string Number,
    AddendumKind Kind,
    AddendumStatus Status,
    string Title,
    string Description,
    int FromVersion,
    int ToVersion,
    decimal PriceChange,
    string Currency,
    IReadOnlyList<ContractDifference> Changes,
    IReadOnlyList<SignatureMethod> RequiredSignatures,
    string ContentHash,
    DateTime IssuedAt,
    DateTime? SignedAt);

public sealed record ContractDto(
    Guid Id,
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    string Number,
    ContractKind Kind,
    RentalContractStatus Status,
    int Version,
    string ContentHash,
    IReadOnlyList<SignatureMethod> RequiredSignatures,
    IReadOnlyList<SignatureMethod> MissingSignatures,
    bool HasUnsignedAddenda,
    ContractTerms Terms,
    IReadOnlyList<ContractSignatureDto> Signatures,
    IReadOnlyList<ContractAddendumDto> Addenda,
    DateTime GeneratedAt,
    DateTime? SignedAt,
    DateTime? ActivatedAt,
    DateTime? ClosedAt,
    DateTime? VoidedAt,
    string? VoidReason);

public sealed record OtpChallengeDto(Guid ChallengeId, Guid? ContractId,Guid? AddendumId, NotificationChannel Channel, string SentTo, DateTime ExpiresAt, int AttemptsLeft);

public sealed record ContractVersionDto(int Version, bool IsCurrent, string ContentHash, string? ReplacedBecause, DateTime? ReplacedAt);

public sealed record ContractVersionDetailDto(int Version, bool IsCurrent, string ContentHash, ContractTerms Terms);

public sealed record ContractComparisonDto(Guid ContractId, int FromVersion, int ToVersion, IReadOnlyList<ContractDifference> Differences);

public sealed record ContractTemplateDto(Guid PartnerId, bool IsDefault, string Title, string Body, string CorporateClause);

public sealed record PlaceholderDto(string Name, string Description);

public sealed record ContractPdf(string FileName, byte[] Content);

public sealed record ContractSentDto(Guid ContractId, string SentTo);

/// <summary>Who a contract belongs to — what the multi-tenant proxy checks.</summary>
public sealed record ContractOwner(Guid ContractId, Guid PartnerId, Guid CustomerId);

internal static class ContractMappings
{
    public static IReadOnlyList<SignatureMethod> Methods(this SignatureRequirement requirement) =>
        Enum.GetValues<SignatureMethod>().Where(m => requirement.HasFlag(m.AsRequirement())).ToList();

    public static ContractDto ToDto(this RentalContract c) => new(
        c.Id, c.BookingId, c.PartnerId, c.CustomerId, c.Number, c.Kind, c.Status, c.CurrentVersion, c.ContentHash,
        c.RequiredSignatures.Methods(), c.MissingSignatures.Methods(), c.HasUnsignedAddenda, c.Terms,
        c.Signatures.OrderBy(s => s.SignedAt).Select(s => new ContractSignatureDto(
            s.Id, s.AddendumId, s.Method, s.SignerName, s.Version, s.ContentHash, s.SignedAt, s.IpAddress, s.UserAgent, s.ImageKey is not null, s.ImageSha256)).ToList(),
        c.Addenda.OrderBy(a => a.Sequence).Select(a => a.ToDto()).ToList(),
        c.GeneratedAt, c.SignedAt, c.ActivatedAt, c.ClosedAt, c.VoidedAt, c.VoidReason);

    public static ContractAddendumDto ToDto(this ContractAddendum a) => new(
        a.Id, a.Number, a.Kind, a.Status, a.Title, a.Description, a.FromVersion, a.ToVersion, a.PriceChange, a.Currency, a.Changes,
        a.RequiredSignatures.Methods(), a.ContentHash, a.IssuedAt, a.SignedAt);

    public static OtpChallengeDto ToDto(this OtpChallenge o) =>
        new(o.Id, o.ContractId, o.AddendumId, o.Channel, o.MaskedDestination, o.ExpiresAt, o.AttemptsLeft);

    public static ContractTemplateDto ToDto(this ContractTemplate t, bool isDefault) => new(t.PartnerId, isDefault, t.Title, t.Body, t.CorporateClause);

    public static ContractOwner Owner(this RentalContract c) => new(c.Id, c.PartnerId, c.CustomerId);

    public static ContractVersionDto ToVersionDto(this ContractMemento m, string? replacedBecause) =>
        new(m.Version, IsCurrent: false, m.ContentHash, replacedBecause, m.SavedAt);
}
