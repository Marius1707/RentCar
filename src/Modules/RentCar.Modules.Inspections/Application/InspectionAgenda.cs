using RentCar.Modules.Inspections.Domain;
using RentCar.Shared.Time;

namespace RentCar.Modules.Inspections.Application;

/// <summary>
/// The inspections of a (local) day for the mechanic's tablet: pickups of confirmed bookings, returns of active rentals
/// (also the overdue ones) and the quality checks of work orders still open. Each item says whether the inspection was
/// already started (and its status), so the tablet can open it or start it.
/// </summary>
public sealed class InspectionAgendaService(
    IInspectionsRepository repository,
    IBookingDirectory bookings,
    IFleetDirectory fleet,
    ICustomerDirectory customers,
    IClock clock)
{
    public async Task<InspectionAgendaDto> GetAsync(Guid? partnerId, DateOnly? date, CancellationToken cancellationToken = default)
    {
        var day = date ?? clock.Today;
        var fromUtc = clock.ToUtc(day.ToDateTime(TimeOnly.MinValue));
        var toUtc = clock.ToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var now = clock.UtcNow;
        bool Ours(Guid owner) => partnerId is null || owner == partnerId;

        var pickups = (await bookings.ListConfirmedPickingUpAsync(fromUtc, toUtc, cancellationToken)).Where(b => Ours(b.PartnerId));
        // Returns of the day and the overdue ones (only when looking at today: an overdue car is today's work).
        var returns = (await bookings.ListActiveReturningBeforeAsync(toUtc, cancellationToken))
            .Where(b => Ours(b.PartnerId) && (b.ReturnAt >= fromUtc || day == clock.Today));
        var checks = await repository.ListAsync(new InspectionFilter(PartnerId: partnerId, Kind: InspectionKind.Maintenance, Status: InspectionStatus.Draft), cancellationToken);

        var vehicles = new Dictionary<Guid, FleetVehicleInfo?>();
        async Task<FleetVehicleInfo?> VehicleAsync(Guid id)
        {
            if (!vehicles.TryGetValue(id, out var vehicle)) vehicles[id] = vehicle = await fleet.GetVehicleAsync(id, cancellationToken);
            return vehicle;
        }

        var items = new List<InspectionAgendaItemDto>();
        foreach (var (booking, kind, at) in pickups.Select(b => (b, InspectionKind.Pickup, b.PickupAt))
                     .Concat(returns.Select(b => (b, InspectionKind.Return, b.ReturnAt))))
        {
            var vehicle = await VehicleAsync(booking.VehicleId);
            var customer = await customers.GetCustomerAsync(booking.CustomerId, cancellationToken);
            var inspection = await repository.GetForBookingAsync(booking.BookingId, kind, cancellationToken);
            items.Add(new InspectionAgendaItemDto(kind, at, kind == InspectionKind.Return && at < now && inspection is not { Status: InspectionStatus.Completed or InspectionStatus.ConfirmedByClient },
                booking.PartnerId, booking.VehicleId, vehicle?.RegistrationNumber ?? "", vehicle is null ? "" : $"{vehicle.Make} {vehicle.Model}",
                booking.BookingId, customer?.FullName, inspection?.Id, inspection?.Status, null));
        }

        foreach (var check in checks)
        {
            var vehicle = await VehicleAsync(check.VehicleId);
            items.Add(new InspectionAgendaItemDto(InspectionKind.Maintenance, check.StartedAt, false, check.PartnerId, check.VehicleId,
                vehicle?.RegistrationNumber ?? "", vehicle is null ? "" : $"{vehicle.Make} {vehicle.Model}", null, null, check.Id, check.Status, (check as MaintenanceInspection)?.Reason));
        }

        return new InspectionAgendaDto(day, items.OrderBy(i => i.ScheduledAt).ToList());
    }
}
