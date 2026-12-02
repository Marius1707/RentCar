using RentCar.Shared.Events;

namespace RentCar.Shared.Contracts;

// Integration events added for the notifications (and other subscribers). All go through their module's outbox.

/// <summary>Every status change of a booking (Booking). Notifications: created, paid, confirmed, rejected, cancelled, no-show, expired …</summary>
public sealed record BookingStatusChangedIntegrationEvent(
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    Guid VehicleId,
    string FromStatus,
    string ToStatus,
    string? Reason,
    DateTime PickupAt,
    DateTime ReturnAt,
    decimal TotalPrice,
    string Currency,
    DateTime OccurredOnUtc,
    string? VehicleClass = null,
    Guid? PickupLocationId = null,
    Guid? ReturnLocationId = null,
    decimal PaidAmount = 0m,
    decimal RefundedAmount = 0m) : IIntegrationEvent;

/// <summary>A contract or an addendum waits for the client's signature (Contracts).</summary>
public sealed record ContractToSignIntegrationEvent(
    Guid ContractId,
    Guid? AddendumId,
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    string DocumentNumber,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>A damage case was opened (Inspections): a mechanic must estimate it.</summary>
public sealed record DamageCaseOpenedIntegrationEvent(
    Guid DamageCaseId,
    Guid PartnerId,
    Guid VehicleId,
    Guid? BookingId,
    string Description,
    int Severity,
    decimal SuggestedCost,
    string Currency,
    bool IsLate,
    DateTime OccurredOnUtc,
    Guid? CustomerId = null) : IIntegrationEvent;

/// <summary>A mechanic estimated a damage case (Inspections): an operator must approve it.</summary>
public sealed record DamageCaseEstimatedIntegrationEvent(
    Guid DamageCaseId,
    Guid PartnerId,
    Guid VehicleId,
    string Description,
    decimal EstimatedCost,
    string Currency,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>An invoice was issued (Payments).</summary>
public sealed record InvoiceIssuedIntegrationEvent(
    Guid InvoiceId,
    Guid PartnerId,
    Guid? CustomerId,
    Guid? CorporateAccountId,
    Guid? BookingId,
    string Number,
    string Type,
    decimal TotalGross,
    string Currency,
    string? BuyerEmail,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>The rest of a deposit hold was released (Payments).</summary>
public sealed record DepositReleasedIntegrationEvent(
    Guid DepositId,
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    decimal Released,
    decimal Captured,
    string Currency,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>
/// A maintenance alert (Maintenance's daily job): a planned service due soon / overdue, or a vehicle document expiring
/// (30 / 7 / 1 days) or expired. <paramref name="Data"/> holds the values for the message templates.
/// </summary>
/// <param name="Kind">"ServiceDue" or "DocumentExpiry".</param>
/// <param name="Level">"DueSoon" / "Overdue", or "30" / "7" / "1" / "expired".</param>
public sealed record MaintenanceAlertIntegrationEvent(
    Guid AlertId,
    string Kind,
    Guid PartnerId,
    Guid VehicleId,
    string Level,
    bool IsCritical,
    IReadOnlyDictionary<string, string> Data,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>A work order was closed (Maintenance).</summary>
public sealed record WorkOrderClosedIntegrationEvent(
    Guid WorkOrderId,
    string Number,
    Guid PartnerId,
    Guid VehicleId,
    string Kind,
    string Title,
    decimal TotalCost,
    string Currency,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>A document was added to a vehicle (Fleet). Maintenance: a car held for expired RCA / ITP is released at once.</summary>
public sealed record VehicleDocumentAddedIntegrationEvent(
    Guid VehicleId,
    Guid PartnerId,
    string Type,
    DateOnly ValidFrom,
    DateOnly ExpiresOn,
    DateTime OccurredOnUtc) : IIntegrationEvent;
