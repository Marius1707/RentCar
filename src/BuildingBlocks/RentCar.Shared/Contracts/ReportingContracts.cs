using RentCar.Shared.Events;

namespace RentCar.Shared.Contracts;

// What Reporting needs from the other modules.
// 1. Integration events (through the owners' outboxes) keep Reporting's read model up to date.
// 2. The *ReportingSource interfaces give a snapshot of the owners' current data, to rebuild the read model
//    (history from before the events existed, or after a bug in a projection). Each is implemented by the owning module.

// ---------------- Fleet ----------------

/// <summary>A vehicle was registered (<paramref name="IsNew"/>) or its details changed (Fleet).</summary>
public sealed record VehicleDetailsChangedIntegrationEvent(
    Guid VehicleId,
    Guid PartnerId,
    Guid LocationId,
    VehicleClass Class,
    string RegistrationNumber,
    string Make,
    string Model,
    bool IsNew,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>Every status change of a vehicle (Fleet): Available, Reserved, Rented, UnderInspection, InService, Damaged, Decommissioned.</summary>
public sealed record VehicleStatusChangedIntegrationEvent(
    Guid VehicleId,
    Guid PartnerId,
    string FromStatus,
    string ToStatus,
    string? Reason,
    DateTime OccurredOnUtc) : IIntegrationEvent;

public sealed record VehicleSnapshot(
    Guid VehicleId,
    Guid PartnerId,
    Guid LocationId,
    VehicleClass Class,
    string RegistrationNumber,
    string Make,
    string Model,
    string Status,
    DateTime RegisteredAt,
    DateTime? DecommissionedAt);

/// <summary>The latest document of each type of a vehicle.</summary>
public sealed record VehicleDocumentSnapshot(Guid VehicleId, Guid PartnerId, string Type, DateOnly ValidFrom, DateOnly ExpiresOn);

/// <summary>Every vehicle (decommissioned ones too) and its latest documents. Implemented by Fleet.</summary>
public interface IFleetReportingSource
{
    Task<IReadOnlyList<VehicleSnapshot>> ListVehiclesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VehicleDocumentSnapshot>> ListLatestDocumentsAsync(CancellationToken cancellationToken = default);
}

// ---------------- Booking ----------------

/// <summary>A booking as it is now (Booking). Money: what Booking recorded (paid, refunded, price lines, penalties and fees).</summary>
public sealed record BookingSnapshot(
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    Guid VehicleId,
    VehicleClass VehicleClass,
    Guid PickupLocationId,
    Guid ReturnLocationId,
    DateTime PickupAt,
    DateTime ReturnAt,
    string Status,
    DateTime CreatedAt,
    DateTime StatusChangedAt,
    DateTime? ConfirmedAt,
    DateTime? StartedAt,
    DateTime? ClosedAt,
    string Currency,
    decimal TotalPrice,
    decimal PaidAmount,
    decimal RefundedAmount,
    IReadOnlyList<BookingLine> PriceLines,
    IReadOnlyList<BookingLine> Charges,
    IReadOnlyList<RentalExtraSelection> Extras);

/// <summary>Every booking. Implemented by Booking.</summary>
public interface IBookingReportingSource
{
    Task<IReadOnlyList<BookingSnapshot>> ListBookingsAsync(CancellationToken cancellationToken = default);
}

// ---------------- Payments ----------------

/// <summary>Money received for a booking (card captured, cash / transfer confirmed by an operator).</summary>
public sealed record PaymentSettledIntegrationEvent(
    Guid PaymentId,
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    decimal Amount,
    string Currency,
    string Method,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>Money given back to the client (gateway refund done, cash / transfer refund confirmed).</summary>
public sealed record RefundSettledIntegrationEvent(
    Guid RefundId,
    Guid PaymentId,
    Guid BookingId,
    Guid PartnerId,
    decimal Amount,
    string Currency,
    string Reason,
    DateTime OccurredOnUtc) : IIntegrationEvent;

public static class CashMovementKinds
{
    public const string Payment = "Payment";
    public const string Refund = "Refund";

    /// <summary>Part of a deposit kept for fees after the return.</summary>
    public const string DepositCapture = "DepositCapture";
}

/// <param name="Amount">Positive for money in (payment, deposit capture), positive as well for a refund — the kind gives the direction.</param>
public sealed record CashMovementSnapshot(Guid Id, string Kind, Guid BookingId, Guid PartnerId, decimal Amount, string Currency, string? Method, DateTime OccurredAt);

public sealed record InvoiceSnapshot(Guid InvoiceId, Guid PartnerId, Guid? BookingId, Guid? CustomerId, string Number, string Type, decimal TotalGross, string Currency, DateTime IssuedAt);

/// <summary>Settled payments, refunds and deposit captures; issued invoices. Implemented by Payments.</summary>
public interface IPaymentReportingSource
{
    Task<IReadOnlyList<CashMovementSnapshot>> ListCashMovementsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<InvoiceSnapshot>> ListInvoicesAsync(CancellationToken cancellationToken = default);
}

// ---------------- Inspections ----------------

/// <summary>A damage case ended (Inspections): Charged to the client, or Waived (insurance, amount 0, operator's decision).</summary>
public sealed record DamageCaseClosedIntegrationEvent(
    Guid DamageCaseId,
    Guid PartnerId,
    Guid VehicleId,
    Guid? BookingId,
    string Status,
    decimal ClientCharge,
    string Currency,
    DateTime OccurredOnUtc) : IIntegrationEvent;

public sealed record DamageCaseSnapshot(
    Guid DamageCaseId,
    Guid PartnerId,
    Guid VehicleId,
    Guid? BookingId,
    Guid? CustomerId,
    string Description,
    int Severity,
    bool IsLate,
    string Status,
    decimal SuggestedCost,
    decimal? EstimatedCost,
    decimal? ApprovedAmount,
    decimal ClientCharge,
    string Currency,
    DateTime OpenedAt,
    DateTime? ApprovedAt,
    DateTime? ClosedAt);

/// <summary>Every damage case. Implemented by Inspections.</summary>
public interface IDamageReportingSource
{
    Task<IReadOnlyList<DamageCaseSnapshot>> ListDamageCasesAsync(CancellationToken cancellationToken = default);
}

// ---------------- Maintenance ----------------

public sealed record WorkOrderSnapshot(
    Guid WorkOrderId,
    Guid PartnerId,
    Guid VehicleId,
    string Number,
    string Kind,
    string Title,
    decimal TotalCost,
    string Currency,
    DateTime ClosedAt);

/// <summary>Closed work orders. Implemented by Maintenance.</summary>
public interface IMaintenanceReportingSource
{
    Task<IReadOnlyList<WorkOrderSnapshot>> ListClosedWorkOrdersAsync(CancellationToken cancellationToken = default);
}
