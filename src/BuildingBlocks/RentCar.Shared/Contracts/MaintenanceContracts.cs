using RentCar.Shared.Events;
using RentCar.Shared.Results;

namespace RentCar.Shared.Contracts;

// ---------------- Inspections → Maintenance (quality check of a work order) ----------------

/// <param name="FailedItems">Checklist items answered "not OK" (labels).</param>
public sealed record MaintenanceInspectionInfo(Guid InspectionId, Guid VehicleId, bool IsCompleted, int? Mileage, IReadOnlyList<string> FailedItems);

/// <summary>Technical (maintenance) inspections, created with the Inspections' MaintenanceInspectionCreator. Implemented by Inspections.</summary>
public interface IMaintenanceInspectionService
{
    /// <summary>Starts a Draft maintenance inspection of the vehicle (the mechanic completes it in the Inspections API).</summary>
    Task<Result<Guid>> StartAsync(Guid vehicleId, string reason, CancellationToken cancellationToken = default);

    Task<MaintenanceInspectionInfo?> GetAsync(Guid inspectionId, CancellationToken cancellationToken = default);
}

// ---------------- Payments → Maintenance (cost / revenue) ----------------

/// <summary>Money collected for bookings (payments minus refunds; pending payments excluded). Implemented by Payments.</summary>
public interface IRevenueDirectory
{
    Task<decimal> GetCollectedRevenueAsync(IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken = default);
}

// ---------------- Identity → Maintenance (alert recipients) ----------------

public sealed record StaffMemberInfo(Guid UserId, string Email, string FullName, string Role, Guid? PartnerId);

/// <summary>Active staff users (admins, operators, mechanics). Implemented by Identity.</summary>
public interface IStaffDirectory
{
    /// <param name="partnerId">Operators / mechanics of this company; admins are returned whatever the company.</param>
    Task<IReadOnlyList<StaffMemberInfo>> ListStaffAsync(Guid? partnerId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);
}

// ---------------- Integration events ----------------

/// <summary>Maintenance took the vehicle out of service (work order or expired documents). Fleet: → InService.</summary>
public sealed record VehicleServiceStartedIntegrationEvent(Guid VehicleId, Guid HoldId, string Reason, DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>The last reason to keep the vehicle out of service ended. Fleet: InService → Available.</summary>
public sealed record VehicleServiceEndedIntegrationEvent(Guid VehicleId, Guid HoldId, string Reason, DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>An operator approved a damage case (Inspections). Maintenance: a DamageRepair work order.</summary>
public sealed record DamageCaseApprovedIntegrationEvent(
    Guid DamageCaseId,
    Guid PartnerId,
    Guid VehicleId,
    Guid? BookingId,
    string Description,
    int Severity,
    decimal ApprovedAmount,
    string Currency,
    DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>
/// A damage reported after the booking was closed was approved for the client (Inspections).
/// Payments: a separate invoice (or a billable item for monthly B2B clients).
/// </summary>
public sealed record LateDamageChargeApprovedIntegrationEvent(
    Guid DamageCaseId,
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    string Description,
    decimal Amount,
    string Currency,
    DateTime OccurredOnUtc) : IIntegrationEvent;
