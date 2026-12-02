using RentCar.Modules.Contracts.Domain.Versioning;
using RentCar.Shared.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Domain;

public enum ContractKind
{
    Standard,

    /// <summary>B2B, on the basis of the corporate client's framework contract.</summary>
    Corporate
}

/// <summary>Signatures a document needs before it counts as signed.</summary>
[Flags]
public enum SignatureRequirement
{
    None = 0,

    /// <summary>The client confirms with a 6-digit code sent by e-mail / SMS.</summary>
    ClientOtp = 1,

    /// <summary>The client draws the signature on the screen at handover.</summary>
    ClientHandwritten = 2
}

public enum SignatureMethod
{
    Otp,
    Handwritten
}

public static class SignatureMethods
{
    public static SignatureRequirement AsRequirement(this SignatureMethod method) => method switch
    {
        SignatureMethod.Otp => SignatureRequirement.ClientOtp,
        SignatureMethod.Handwritten => SignatureRequirement.ClientHandwritten,
        _ => SignatureRequirement.None
    };
}

/// <summary>
/// Rental contract (spec §6) — the ORIGINATOR of the Memento pattern: <see cref="CreateMemento"/> captures the
/// current version (terms + hash), and every change goes through <see cref="Amend"/> with an addendum.
/// Built by <see cref="Building.RentalContractBuilder"/>; statuses Draft → PendingSignature → Signed → Active → Closed, or Voided.
/// </summary>
public sealed class RentalContract : AggregateRoot
{
    private readonly List<ContractSignature> _signatures = [];
    private readonly List<ContractAddendum> _addenda = [];

    private RentalContract()
    {
        // EF Core
    }

    internal RentalContract(
        Guid bookingId,
        Guid partnerId,
        Guid customerId,
        string number,
        int year,
        int sequence,
        ContractKind kind,
        ContractTerms terms,
        SignatureRequirement requiredSignatures,
        DateTime sourceConfirmedAt,
        DateTime utcNow)
    {
        BookingId = bookingId;
        PartnerId = partnerId;
        CustomerId = customerId;
        Number = number;
        Year = year;
        Sequence = sequence;
        Kind = kind;
        Terms = terms;
        RequiredSignatures = requiredSignatures;
        SourceConfirmedAt = sourceConfirmedAt;
        GeneratedAt = utcNow;
        Status = RentalContractStatus.Draft;
        CurrentVersion = 1;
        ContentHash = ContractContentHasher.HashContract(number, CurrentVersion, terms);
        Raise(new ContractToSignIntegrationEvent(Id, null, bookingId, partnerId, customerId, number, utcNow));
    }

    public Guid BookingId { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>Per company and year, e.g. CTR-2026-000001.</summary>
    public string Number { get; private set; } = null!;

    public int Year { get; private set; }

    public int Sequence { get; private set; }

    public ContractKind Kind { get; private set; }

    public RentalContractStatus Status { get; private set; }

    /// <summary>1 for the original; +1 for each addendum.</summary>
    public int CurrentVersion { get; private set; }

    /// <summary>Content of the current version.</summary>
    public ContractTerms Terms { get; private set; } = null!;

    /// <summary>SHA-256 of the current version (number + version + terms).</summary>
    public string ContentHash { get; private set; } = null!;

    public SignatureRequirement RequiredSignatures { get; private set; }

    /// <summary>When the booking was confirmed (the event that produced this contract) — idempotency key.</summary>
    public DateTime SourceConfirmedAt { get; private set; }

    public DateTime GeneratedAt { get; private set; }

    public DateTime? SignedAt { get; private set; }

    public DateTime? ActivatedAt { get; private set; }

    public DateTime? ClosedAt { get; private set; }

    public DateTime? VoidedAt { get; private set; }

    public string? VoidReason { get; private set; }

    public IReadOnlyList<ContractSignature> Signatures => _signatures;

    public IReadOnlyList<ContractAddendum> Addenda => _addenda;

    public bool HasUnsignedAddenda => _addenda.Any(a => a.Status == AddendumStatus.PendingSignature);

    public int NextAddendumSequence => _addenda.Count + 1;

    public bool IsAwaitingSignature => Status is RentalContractStatus.Draft or RentalContractStatus.PendingSignature;

    /// <summary>Signatures still needed on the current version (only while the contract is not signed).</summary>
    public SignatureRequirement MissingSignatures =>
        IsAwaitingSignature ? RequiredSignatures & ~Collected(addendumId: null, CurrentVersion) : SignatureRequirement.None;

    public ContractAddendum? FindAddendum(Guid addendumId) => _addenda.FirstOrDefault(a => a.Id == addendumId);

    public bool HasAddendumFrom(string sourceKey) => _addenda.Any(a => a.SourceKey == sourceKey);

    public RentalContractSummary ToSummary() => new(Id, Number, Status, CurrentVersion, HasUnsignedAddenda);

    // ---- Signing ----

    /// <summary>First signing step (code requested / signature drawn): Draft → PendingSignature.</summary>
    public Result StartSigning() =>
        Status switch
        {
            RentalContractStatus.Draft => Set(RentalContractStatus.PendingSignature),
            RentalContractStatus.PendingSignature => Result.Success(),
            _ => ContractErrors.InvalidStatus(Status, "sign")
        };

    /// <summary>Whether a signature of this kind can be added now — checked before anything is sent or stored.</summary>
    public Result CanAcceptSignature(SignatureMethod method, Guid? addendumId)
    {
        if (addendumId is { } id)
        {
            var addendum = FindAddendum(id);
            if (addendum is null) return ContractErrors.AddendumNotFound(id);
            if (addendum.Status != AddendumStatus.PendingSignature) return ContractErrors.AlreadySigned(method);
            if (!addendum.RequiredSignatures.HasFlag(method.AsRequirement())) return ContractErrors.SignatureNotRequired(method);
            return Collected(id, addendum.ToVersion).HasFlag(method.AsRequirement()) ? ContractErrors.AlreadySigned(method) : Result.Success();
        }

        if (!IsAwaitingSignature) return ContractErrors.InvalidStatus(Status, "sign");
        if (!RequiredSignatures.HasFlag(method.AsRequirement())) return ContractErrors.SignatureNotRequired(method);
        return Collected(null, CurrentVersion).HasFlag(method.AsRequirement()) ? ContractErrors.AlreadySigned(method) : Result.Success();
    }

    /// <summary>The hash a signature of the contract (or of an addendum) must carry.</summary>
    public string HashToSign(Guid? addendumId) => addendumId is { } id ? FindAddendum(id)?.ContentHash ?? string.Empty : ContentHash;

    public int VersionToSign(Guid? addendumId) => addendumId is { } id ? FindAddendum(id)?.ToVersion ?? 0 : CurrentVersion;

    /// <summary>
    /// Adds a signature of the contract or of one of its addenda. It must be on the current content (same version
    /// and hash). When every required signature is there: contract → Signed / addendum → Signed.
    /// </summary>
    public Result AddSignature(ContractSignature signature, DateTime utcNow)
    {
        if (signature.ContractId != Id) return ContractErrors.NotFound(signature.ContractId);

        var allowed = CanAcceptSignature(signature.Method, signature.AddendumId);
        if (allowed.IsFailure) return allowed;

        if (signature.Version != VersionToSign(signature.AddendumId) || signature.ContentHash != HashToSign(signature.AddendumId))
        {
            return ContractErrors.ContentChanged;
        }

        _signatures.Add(signature);

        if (signature.AddendumId is { } addendumId)
        {
            var addendum = FindAddendum(addendumId)!;
            if ((addendum.RequiredSignatures & ~Collected(addendumId, addendum.ToVersion)) == SignatureRequirement.None)
            {
                addendum.MarkSigned(utcNow);
                Raise(new ContractDocumentSignedDomainEvent(Id, addendumId, utcNow));
            }

            return Result.Success();
        }

        Status = RentalContractStatus.PendingSignature;
        if (MissingSignatures == SignatureRequirement.None)
        {
            Status = RentalContractStatus.Signed;
            SignedAt = utcNow;
            Raise(new ContractDocumentSignedDomainEvent(Id, null, utcNow));
        }

        return Result.Success();
    }

    // ---- Lifecycle (from Booking's events) ----

    /// <summary>Handover done: Signed → Active. Repeated delivery: no-op.</summary>
    public Result Activate(DateTime utcNow)
    {
        if (Status == RentalContractStatus.Active) return Result.Success();
        if (Status != RentalContractStatus.Signed) return ContractErrors.InvalidStatus(Status, "activate");

        Status = RentalContractStatus.Active;
        ActivatedAt = utcNow;
        return Result.Success();
    }

    /// <summary>Vehicle returned: Active → Closed. Repeated delivery: no-op.</summary>
    public Result Close(DateTime utcNow)
    {
        if (Status == RentalContractStatus.Closed) return Result.Success();
        if (Status != RentalContractStatus.Active) return ContractErrors.InvalidStatus(Status, "close");

        Status = RentalContractStatus.Closed;
        ClosedAt = utcNow;
        return Result.Success();
    }

    /// <summary>The booking will not be rented (cancelled, no-show, confirmation undone). Repeated delivery: no-op.</summary>
    public Result Void(string reason, DateTime utcNow)
    {
        if (Status == RentalContractStatus.Voided) return Result.Success();
        if (Status is RentalContractStatus.Active or RentalContractStatus.Closed) return ContractErrors.InvalidStatus(Status, "void");

        Status = RentalContractStatus.Voided;
        VoidedAt = utcNow;
        VoidReason = reason;
        return Result.Success();
    }

    // ---- MEMENTO: originator side ----

    /// <summary>Immutable snapshot of the current version, to be kept by the caretaker (<see cref="ContractHistory"/>).</summary>
    public ContractMemento CreateMemento(string reason, DateTime utcNow) => new(Id, CurrentVersion, Terms, ContentHash, reason, utcNow);

    /// <summary>
    /// Applies an addendum built by <see cref="Building.AddendumBuilder"/>: the contract moves to the addendum's
    /// version and terms. Save a memento of the current version first. A change made before the contract is signed
    /// needs no separate signature — the client signs the contract on the new version.
    /// </summary>
    public Result Amend(PreparedAddendum prepared, DateTime utcNow)
    {
        if (Status is RentalContractStatus.Closed or RentalContractStatus.Voided) return ContractErrors.InvalidStatus(Status, "amend");

        var addendum = prepared.Addendum;
        if (addendum.ContractId != Id) return ContractErrors.NotFound(addendum.ContractId);
        if (addendum.FromVersion != CurrentVersion) return ContractErrors.VersionMismatch(addendum.FromVersion, CurrentVersion);

        if (IsAwaitingSignature)
        {
            addendum.WaiveSignature();
        }

        _addenda.Add(addendum);
        CurrentVersion = addendum.ToVersion;
        Terms = prepared.NewTerms;
        ContentHash = ContractContentHasher.HashContract(Number, CurrentVersion, Terms);
        Raise(new ContractAmendedDomainEvent(Id, addendum.Id, CurrentVersion, utcNow));
        if (addendum.Status == AddendumStatus.PendingSignature)
        {
            Raise(new ContractToSignIntegrationEvent(Id, addendum.Id, BookingId, PartnerId, CustomerId, addendum.Number, utcNow));
        }
        return Result.Success();
    }

    private SignatureRequirement Collected(Guid? addendumId, int version) =>
        _signatures
            .Where(s => s.AddendumId == addendumId && s.Version == version)
            .Aggregate(SignatureRequirement.None, (all, s) => all | s.Method.AsRequirement());

    private Result Set(RentalContractStatus status)
    {
        Status = status;
        return Result.Success();
    }
}

/// <summary>An addendum built for a contract, with the contract's terms after the change.</summary>
public sealed record PreparedAddendum(ContractAddendum Addendum, ContractTerms NewTerms);

/// <summary>The contract or an addendum got all its signatures (e-mail the PDF to the client).</summary>
public sealed record ContractDocumentSignedDomainEvent(Guid ContractId, Guid? AddendumId, DateTime OccurredOnUtc) : IDomainEvent;

public sealed record ContractAmendedDomainEvent(Guid ContractId, Guid AddendumId, int Version, DateTime OccurredOnUtc) : IDomainEvent;
