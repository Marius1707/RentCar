using RentCar.Shared.Events;

namespace RentCar.Shared.Contracts;

// Events raised by Booking for other modules. They go through Booking's outbox (same transaction as the
// booking) and are delivered at least once — handlers must be idempotent.

/// <summary>A booking now holds the vehicle firmly (confirmed, or reassigned while confirmed). Fleet: vehicle → Reserved.</summary>
public sealed record BookingVehicleReservedIntegrationEvent(Guid BookingId, Guid VehicleId, DateTime PickupAt, DateTime ReturnAt, DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>A booking no longer holds the vehicle (cancelled, no-show, reassigned, confirmation undone). Fleet: Reserved → Available.</summary>
public sealed record BookingVehicleReleasedIntegrationEvent(Guid BookingId, Guid VehicleId, string Reason, DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>Handover done. Fleet: vehicle → Rented.</summary>
public sealed record BookingRentalStartedIntegrationEvent(Guid BookingId, Guid VehicleId, int Mileage, DateTime OccurredOnUtc) : IIntegrationEvent;

/// <param name="Code">For an extra line: the <see cref="ExtraType"/> name (null for other lines and for bookings made before it existed).</param>
public sealed record BookingLine(string Kind, string Description, decimal Amount, string? Code = null);

/// <summary>
/// Vehicle returned and booking closed.
/// Fleet: vehicle → UnderInspection, then Available when no new damage (<paramref name="ReturnInspectionPassed"/>).
/// Payments: rental invoice + after-return fees invoice (or monthly B2B billing). Identity: loyalty points.
/// </summary>
public sealed record BookingRentalCompletedIntegrationEvent(
    Guid BookingId,
    Guid VehicleId,
    int Mileage,
    bool ReturnInspectionPassed,
    DateTime OccurredOnUtc,
    Guid PartnerId = default,
    Guid CustomerId = default,
    string Currency = "MDL",
    decimal RentalTotal = 0m,
    DateTime PickupAt = default,
    DateTime ReturnAt = default,
    IReadOnlyList<BookingLine>? PriceLines = null,
    IReadOnlyList<BookingLine>? Fees = null) : IIntegrationEvent;

/// <summary>
/// Operator confirmed the booking. Contracts: Draft contract (parties, vehicle, interval, detailed price, extras, deposit, conditions).
/// </summary>
public sealed record BookingConfirmedIntegrationEvent(
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    Guid VehicleId,
    Guid PickupLocationId,
    Guid ReturnLocationId,
    DateTime PickupAt,
    DateTime ReturnAt,
    string Currency,
    decimal Total,
    decimal Deposit,
    IReadOnlyList<BookingLine> PriceLines,
    IReadOnlyList<RentalExtraSelection> Extras,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>A confirmed booking will not be rented (cancelled, no-show, confirmation undone). Contracts: contract Voided.</summary>
public sealed record BookingWithdrawnIntegrationEvent(Guid BookingId, string Reason, DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>
/// The return time of an active rental changed: extension, or its undo (<paramref name="IsReverted"/>).
/// <paramref name="PriceChange"/> is negative for an undo. Contracts: addendum + snapshot of the previous version.
/// </summary>
public sealed record BookingExtendedIntegrationEvent(
    Guid BookingId,
    DateTime PreviousReturnAt,
    DateTime NewReturnAt,
    decimal PriceChange,
    decimal NewTotal,
    string Currency,
    IReadOnlyList<BookingLine> Lines,
    bool IsReverted,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>The booking moved to another vehicle (reassignment or its undo). Contracts: addendum + snapshot of the previous version.</summary>
public sealed record BookingVehicleChangedIntegrationEvent(Guid BookingId, Guid PreviousVehicleId, Guid NewVehicleId, DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>A cancellation or no-show penalty was kept. Payments: penalty invoice (or monthly B2B billing).</summary>
public sealed record BookingPenaltyChargedIntegrationEvent(
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    string Kind,
    string Description,
    decimal Amount,
    string Currency,
    DateTime OccurredOnUtc) : IIntegrationEvent;
