using Microsoft.Extensions.Logging;
using RentCar.Modules.Bookings.Application.Commands;
using RentCar.Modules.Bookings.Domain;

namespace RentCar.Modules.Bookings.Application;

/// <summary>
/// The real <see cref="IVehicleBookingsReassigner"/> (Shared) used by Maintenance: each booking holding the vehicle
/// is moved with the existing <see cref="ReassignVehicleCommand"/> through the invoker (validation chain, audit, undo,
/// contract addendum) to a free vehicle of the same company, class and pickup location. An active rental cannot be
/// moved (the client has the car). When nothing fits, other free vehicles at the location are proposed.
/// </summary>
internal sealed class VehicleBookingsReassigner(
    IBookingRepository repository,
    AvailabilityService availability,
    IFleetDirectory fleet,
    BookingCommandFactory commands,
    IBookingCommandInvoker invoker,
    ILogger<VehicleBookingsReassigner> logger) : IVehicleBookingsReassigner
{
    public async Task<IReadOnlyList<BookingReassignmentResult>> ReassignAffectedBookingsAsync(
        Guid vehicleId, DateTime fromUtc, DateTime untilUtc, string reason, CancellationToken cancellationToken = default)
    {
        var results = new List<BookingReassignmentResult>();
        foreach (var booking in await repository.ListBlockingForVehicleAsync(vehicleId, fromUtc, untilUtc, cancellationToken))
        {
            results.Add(booking.Status == BookingStatus.Active
                ? Failed(booking, "The rental is in progress; the vehicle is with the client.", []) with { IsActiveRental = true }
                : await MoveAsync(booking, vehicleId, cancellationToken));
        }

        logger.LogInformation("Vehicle {VehicleId} ({Reason}): {Moved} of {Total} booking(s) reassigned",
            vehicleId, reason, results.Count(r => r.Moved), results.Count);
        return results;
    }

    private async Task<BookingReassignmentResult> MoveAsync(Booking booking, Guid vehicleId, CancellationToken cancellationToken)
    {
        var sameClass = await availability.FindFreeVehiclesAsync(
            new FleetVehicleSearch { PartnerId = booking.PartnerId, Class = booking.VehicleClass, LocationId = booking.PickupLocationId },
            booking.PickupAt, booking.ReturnAt, cancellationToken);

        string? lastError = null;
        foreach (var candidate in sameClass.Where(v => v.VehicleId != vehicleId))
        {
            var moved = await invoker.ExecuteAsync(commands.Reassign(booking.Id, new ReassignVehicleRequest(candidate.VehicleId)), cancellationToken);
            if (moved.IsSuccess)
            {
                return new BookingReassignmentResult(booking.Id, booking.CustomerId, booking.PickupAt, booking.ReturnAt,
                    candidate.VehicleId, Describe(candidate), null, []);
            }

            lastError = moved.Error.Message; // e.g. taken meanwhile: try the next one
        }

        var anyClass = await availability.FindFreeVehiclesAsync(
            new FleetVehicleSearch { PartnerId = booking.PartnerId, LocationId = booking.PickupLocationId }, booking.PickupAt, booking.ReturnAt, cancellationToken);
        var alternatives = anyClass.Where(v => v.VehicleId != vehicleId).Take(3).Select(v => $"{Describe(v)}, clasa {v.Class}").ToList();
        var current = await fleet.GetVehicleAsync(vehicleId, cancellationToken);
        return Failed(booking, lastError ?? $"No other free {booking.VehicleClass} vehicle at the pickup location{(current is null ? string.Empty : $" (instead of {Describe(current)})")}.", alternatives);
    }

    private static BookingReassignmentResult Failed(Booking booking, string reason, IReadOnlyList<string> alternatives) =>
        new(booking.Id, booking.CustomerId, booking.PickupAt, booking.ReturnAt, null, null, reason, alternatives);

    private static string Describe(FleetVehicleInfo v) => $"{v.Make} {v.Model} ({v.RegistrationNumber})";
}
