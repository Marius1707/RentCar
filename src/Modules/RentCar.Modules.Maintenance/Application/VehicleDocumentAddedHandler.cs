using Microsoft.Extensions.Logging;
using RentCar.Modules.Maintenance.Application.Mediation;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Time;

namespace RentCar.Modules.Maintenance.Application;

/// <summary>
/// Fleet → Maintenance: a document was added. A car held for expired RCA / ITP is released at once (through the
/// mediator) when its mandatory documents are valid again — not only at the next run of the alert job. Idempotent.
/// </summary>
public sealed class VehicleDocumentAddedHandler(
    IMaintenanceRepository repository,
    IMaintenanceMediator mediator,
    IFleetDirectory fleet,
    IClock clock,
    ILogger<VehicleDocumentAddedHandler> logger) : IDomainEventHandler<VehicleDocumentAddedIntegrationEvent>
{
    public async Task HandleAsync(VehicleDocumentAddedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var holds = await repository.ListOpenHoldsAsync(e.VehicleId, cancellationToken);
        if (!holds.Any(h => h.Reason == HoldReason.ExpiredDocuments)) return;

        var today = clock.Today;
        var invalid = await fleet.GetInvalidMandatoryDocumentsAsync(e.VehicleId, today, today, cancellationToken);
        if (invalid.Count > 0)
        {
            logger.LogInformation("Vehicle {VehicleId}: {Type} added, still missing {Missing}", e.VehicleId, e.Type, string.Join(", ", invalid));
            return;
        }

        var free = await mediator.VehicleLeavingServiceAsync(new ServiceExit(e.VehicleId, HoldReason.ExpiredDocuments, null, $"{e.Type} reînnoit"), cancellationToken);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) throw new InvalidOperationException($"Release of vehicle {e.VehicleId} not saved: {saved.Error.Message}"); // the outbox retries

        logger.LogInformation("Vehicle {VehicleId}: {Type} renewed, released{Free}", e.VehicleId, e.Type, free ? string.Empty : " (another reason keeps it in service)");
    }
}
