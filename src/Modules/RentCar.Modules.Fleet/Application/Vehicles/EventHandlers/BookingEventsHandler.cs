using Microsoft.Extensions.Logging;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Shared.Events;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Fleet.Application.Vehicles.EventHandlers;

/// <summary>
/// Keeps the physical vehicle status in line with the bookings (events from Shared, no reference to Booking).
/// The vehicle status describes the car right now; the booking calendar is Booking's business, so a
/// transition that does not fit the current status (e.g. a future booking confirmed while the car is
/// rented) is logged and skipped instead of failing the booking.
/// </summary>
internal sealed class BookingEventsHandler(
    IVehicleRepository vehicles,
    IClock clock,
    ILogger<BookingEventsHandler> logger) :
    IDomainEventHandler<BookingVehicleReservedIntegrationEvent>,
    IDomainEventHandler<BookingVehicleReleasedIntegrationEvent>,
    IDomainEventHandler<BookingRentalStartedIntegrationEvent>,
    IDomainEventHandler<BookingRentalCompletedIntegrationEvent>,
    IDomainEventHandler<VehicleInspectedIntegrationEvent>,
    IDomainEventHandler<VehicleServiceStartedIntegrationEvent>,
    IDomainEventHandler<VehicleServiceEndedIntegrationEvent>
{
    private DateTime UtcNow => clock.UtcNow;

    private DateOnly Today => clock.Today;

    public Task HandleAsync(BookingVehicleReservedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ApplyAsync(e.VehicleId, e.BookingId, cancellationToken, v => v.Status == VehicleStatus.Available ? v.Reserve(UtcNow, Today, Reason(e.BookingId)) : Skip(v, "reserve"));

    public Task HandleAsync(BookingVehicleReleasedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ApplyAsync(e.VehicleId, e.BookingId, cancellationToken, v => v.Status == VehicleStatus.Reserved ? v.CancelReservation(UtcNow, $"{Reason(e.BookingId)}: {e.Reason}") : Skip(v, "release"));

    public Task HandleAsync(BookingRentalStartedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ApplyAsync(e.VehicleId, e.BookingId, cancellationToken, v =>
        {
            if (v.Status == VehicleStatus.Available)
            {
                var reserved = v.Reserve(UtcNow, Today, Reason(e.BookingId));
                if (reserved.IsFailure) return reserved;
            }

            var started = v.StartRental(UtcNow, Reason(e.BookingId));
            return started.IsFailure ? started : v.UpdateMileage(Math.Max(e.Mileage, v.Mileage));
        });

    public Task HandleAsync(BookingRentalCompletedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ApplyAsync(e.VehicleId, e.BookingId, cancellationToken, v =>
        {
            // Usually already UnderInspection (return inspection completed); otherwise the car comes back now.
            if (v.Status == VehicleStatus.Rented)
            {
                var returned = v.Return(UtcNow, Reason(e.BookingId));
                if (returned.IsFailure) return returned;
            }

            if (v.Status != VehicleStatus.UnderInspection) return Skip(v, "complete the return inspection");

            v.UpdateMileage(Math.Max(e.Mileage, v.Mileage));
            return e.ReturnInspectionPassed
                ? v.CompleteInspection(UtcNow, "Return inspection passed, no severe damage")
                : v.ReportDamage(UtcNow, "Severe damage found at return inspection");
        });

    /// <summary>Maintenance took the car out of service. A rented car cannot be (the work order waits for its return).</summary>
    public Task HandleAsync(VehicleServiceStartedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ApplyAsync(e.VehicleId, e.HoldId, cancellationToken, v =>
            v.Status is VehicleStatus.InService or VehicleStatus.Rented or VehicleStatus.Decommissioned
                ? Skip(v, "send to service")
                : v.SendToService(UtcNow, e.Reason));

    /// <summary>Maintenance: nothing keeps the car in service any more → Available.</summary>
    public Task HandleAsync(VehicleServiceEndedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ApplyAsync(e.VehicleId, e.HoldId, cancellationToken, v =>
            v.Status == VehicleStatus.InService ? v.CompleteService(UtcNow, e.Reason) : Skip(v, "complete the service"));

    /// <summary>Inspections: mileage read at the inspection; a return inspection of a rented car puts it UnderInspection.</summary>
    public Task HandleAsync(VehicleInspectedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ApplyAsync(e.VehicleId, e.BookingId ?? Guid.Empty, cancellationToken, v =>
        {
            if (e.Mileage > v.Mileage)
            {
                var updated = v.UpdateMileage(e.Mileage);
                if (updated.IsFailure) return updated;
            }

            return e.Kind == InspectionKind.Return && v.Status == VehicleStatus.Rented
                ? v.Return(UtcNow, $"Return inspection {e.InspectionId}")
                : Result.Success();
        });

    private async Task ApplyAsync(Guid vehicleId, Guid bookingId, CancellationToken cancellationToken, Func<Vehicle, Result> change)
    {
        var vehicle = await vehicles.GetByIdAsync(vehicleId, includeDocuments: true, cancellationToken);
        if (vehicle is null)
        {
            logger.LogWarning("Booking {BookingId} refers to unknown vehicle {VehicleId}.", bookingId, vehicleId);
            return;
        }

        var result = change(vehicle);
        if (result.IsFailure)
        {
            logger.LogWarning("Vehicle {VehicleId} not updated for booking {BookingId}: {Error}", vehicleId, bookingId, result.Error.Message);
            return;
        }

        var saved = await vehicles.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            // Usually a concurrent change of the same car (events of Booking, Inspections and Maintenance arrive through
            // different outboxes). Throwing makes the outbox deliver the event again on a fresh read; the handlers are
            // idempotent (an already applied transition is skipped or rejected and logged).
            logger.LogWarning("Vehicle {VehicleId} update for booking {BookingId} not saved, will be retried: {Error}", vehicleId, bookingId, saved.Error.Message);
            throw new InvalidOperationException($"Vehicle {vehicleId} update for booking {bookingId} not saved: {saved.Error.Message}");
        }
    }

    private Result Skip(Vehicle vehicle, string action)
    {
        logger.LogInformation("Vehicle {VehicleId} is {Status}; '{Action}' from booking skipped.", vehicle.Id, vehicle.Status, action);
        return Result.Success();
    }

    private static string Reason(Guid bookingId) => $"Booking {bookingId}";
}
