using Microsoft.Extensions.Logging;
using RentCar.Modules.Fleet.Domain.Vehicles.Events;
using RentCar.Shared.Events;

namespace RentCar.Modules.Fleet.Application.Vehicles.EventHandlers;

/// <summary>
/// Placeholder subscriber that logs every status change. Booking, Maintenance and Notifications
/// will react to vehicle status changes through integration events published from here.
/// </summary>
internal sealed class LogVehicleStatusChangedHandler(ILogger<LogVehicleStatusChangedHandler> logger)
    : IDomainEventHandler<VehicleStatusChangedDomainEvent>
{
    public Task HandleAsync(VehicleStatusChangedDomainEvent domainEvent, CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "Vehicle {VehicleId} changed status {From} -> {To} via {Transition}. Reason: {Reason}",
            domainEvent.VehicleId,
            domainEvent.From,
            domainEvent.To,
            domainEvent.Transition,
            domainEvent.Reason ?? "-");

        return Task.CompletedTask;
    }
}
