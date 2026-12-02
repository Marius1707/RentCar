using RentCar.Shared.Results;

namespace RentCar.Shared.Contracts;

// Contracts towards the Payments, Contracts and Inspections modules.
// Payments and Contracts are implemented; Inspections still registers a stub.

// ---------------- Payments ----------------

/// <summary>Payment methods (spec §4). Each one is a family of the Payments Abstract Factory.</summary>
public enum PaymentMethod
{
    /// <summary>Online card payment through the configured gateway.</summary>
    Card,

    /// <summary>Cash at the counter; confirmed by an operator.</summary>
    Cash,

    /// <summary>Bank transfer, for corporate (B2B) clients; pending until an operator confirms it.</summary>
    BankTransfer
}

public enum PaymentOutcome
{
    /// <summary>Money received (card).</summary>
    Completed,

    /// <summary>Accepted, money expected later (cash at the counter, bank transfer).</summary>
    Pending
}

/// <param name="CardToken">Card token from the payment page (simulated: a test card number). Card only; when
/// omitted, the card already used for this booking is charged again.</param>
public sealed record ChargeRequest(
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    decimal Amount,
    string Currency,
    PaymentMethod Method,
    string Description,
    string? CardToken = null);

public sealed record PaymentReceipt(Guid PaymentId, decimal Amount, string Currency, PaymentOutcome Outcome);

public sealed record DepositRequest(
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    decimal Amount,
    string Currency,
    PaymentMethod Method,
    string? CardToken = null);

public sealed record DepositHold(Guid HoldId, decimal Amount, string Currency);

public interface IPaymentService
{
    /// <summary>Charges the customer (rental, extension, fees above the deposit) with the given method.</summary>
    Task<Result<PaymentReceipt>> ChargeAsync(ChargeRequest request, CancellationToken cancellationToken = default);

    /// <summary>Refunds up to <paramref name="amount"/> of what was paid for the booking; pending payments are cancelled instead.</summary>
    Task<Result> RefundAsync(Guid bookingId, decimal amount, string currency, string reason, CancellationToken cancellationToken = default);

    /// <summary>Whether a deposit of this amount can be pre-authorised for the customer.</summary>
    Task<bool> CanCoverDepositAsync(Guid customerId, decimal amount, string currency, CancellationToken cancellationToken = default);

    /// <summary>Blocks the deposit at pickup.</summary>
    Task<Result<DepositHold>> PreAuthorizeDepositAsync(DepositRequest request, CancellationToken cancellationToken = default);

    /// <summary>Takes (part of) the blocked deposit, e.g. for fees after return.</summary>
    Task<Result> CaptureDepositAsync(Guid holdId, decimal amount, string reason, CancellationToken cancellationToken = default);

    /// <summary>Releases whatever is still blocked.</summary>
    Task<Result> ReleaseDepositAsync(Guid holdId, CancellationToken cancellationToken = default);

    /// <summary>Amount of the booking's <paramref name="method"/> payments still waiting for an operator's confirmation (e.g. cash not yet received).</summary>
    Task<decimal> GetUnconfirmedAmountAsync(Guid bookingId, PaymentMethod method, CancellationToken cancellationToken = default);
}

// ---------------- Contracts ----------------

public enum RentalContractStatus
{
    Draft,
    PendingSignature,
    Signed,
    Active,
    Closed,
    Voided
}

/// <summary>Contract attached to the booking at handover.</summary>
public sealed record RentalContractInfo(Guid ContractId, string Number);

/// <param name="Version">Current version (1 = original; each addendum adds one).</param>
/// <param name="HasUnsignedAddenda">An addendum (extension, vehicle change) still waits for the client's signature.</param>
public sealed record RentalContractSummary(Guid ContractId, string Number, RentalContractStatus Status, int Version, bool HasUnsignedAddenda)
{
    /// <summary>The vehicle may be handed over: contract signed and every addendum signed.</summary>
    public bool IsReadyForHandover => Status == RentalContractStatus.Signed && !HasUnsignedAddenda;
}

/// <summary>
/// The Contracts module seen by Booking. Contracts are created and changed from Booking's integration events
/// (confirmed, extended, vehicle changed, started, completed, withdrawn); Booking only reads their state.
/// </summary>
public interface IRentalContractService
{
    /// <summary>The current (not voided) contract of the booking, or null when none has been generated yet.</summary>
    Task<RentalContractSummary?> GetForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);
}

// ---------------- Inspections ----------------

public sealed record VehicleCondition(int Mileage, int FuelLevelPercent, bool IsClean, string? Notes);

/// <param name="EstimatedCost">What the client pays for the damage: the amount approved in its damage case (0 when covered by full insurance or waived).</param>
public sealed record DamageFinding(string Description, decimal EstimatedCost, Guid? DamageCaseId = null);

/// <param name="NewDamages">Damages found at return that were not there at pickup (empty for a pickup inspection).</param>
/// <param name="HasSevereDamage">A new damage is severe enough to take the vehicle out of service (Fleet: Damaged).</param>
/// <param name="CompletedAt">When the inspection was completed — the moment the car was physically back, for late fees.</param>
public sealed record InspectionReport(
    Guid InspectionId,
    VehicleCondition Condition,
    IReadOnlyList<DamageFinding> NewDamages,
    bool HasSevereDamage = false,
    DateTime? CompletedAt = null);

/// <summary>
/// Inspections seen by Booking's RentalFacade. A detailed inspection can be done beforehand through the Inspections
/// API (checklist, damages with photos); otherwise the facade's readings produce a quick one.
/// </summary>
public interface IInspectionService
{
    /// <summary>The completed pickup inspection of the booking, or a quick one made from <paramref name="condition"/> if there is none.</summary>
    Task<Result<InspectionReport>> PerformPickupInspectionAsync(Guid bookingId, Guid vehicleId, VehicleCondition condition, CancellationToken cancellationToken = default);

    /// <summary>
    /// Return inspection, compared with the pickup one. Fails while a damage case of a new damage is not decided yet
    /// (estimated by the mechanic and approved / waived by the operator); new damages come with the approved client charge.
    /// </summary>
    Task<Result<InspectionReport>> PerformReturnInspectionAsync(Guid bookingId, Guid vehicleId, Guid pickupInspectionId, VehicleCondition condition, CancellationToken cancellationToken = default);
}
