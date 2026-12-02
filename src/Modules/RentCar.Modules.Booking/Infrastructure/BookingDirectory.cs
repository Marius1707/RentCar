using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Bookings.Domain;
using RentCar.Modules.Bookings.Infrastructure.Persistence;

namespace RentCar.Modules.Bookings.Infrastructure;

/// <summary>Implements the Shared <see cref="IBookingDirectory"/> for other modules (read-only, not tenant-filtered).</summary>
internal sealed class BookingDirectory(BookingDbContext dbContext) : IBookingDirectory
{
    public async Task<BookingInfo?> GetBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
    {
        var b = await dbContext.Bookings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == bookingId, cancellationToken);
        return b is null ? null : ToInfo(b);
    }

    public async Task<IReadOnlyList<BookingInfo>> ListCompletedBookingsOfVehicleAsync(Guid vehicleId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default) =>
        (await dbContext.Bookings.AsNoTracking()
            .Where(b => b.VehicleId == vehicleId && b.Status == BookingStatus.Completed && b.ReturnedAt >= fromUtc && b.ReturnedAt < toUtc)
            .ToListAsync(cancellationToken))
        .Select(ToInfo)
        .ToList();

    public async Task<IReadOnlyList<BookingInfo>> ListConfirmedPickingUpAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default) =>
        (await dbContext.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.Confirmed && b.PickupAt >= fromUtc && b.PickupAt < toUtc)
            .ToListAsync(cancellationToken))
        .Select(ToInfo)
        .ToList();

    public async Task<IReadOnlyList<BookingInfo>> ListActiveReturningBeforeAsync(DateTime beforeUtc, CancellationToken cancellationToken = default) =>
        (await dbContext.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.Active && b.ReturnAt < beforeUtc)
            .ToListAsync(cancellationToken))
        .Select(ToInfo)
        .ToList();

    private static BookingInfo ToInfo(Booking b) =>
        new(b.Id, b.PartnerId, b.CustomerId, b.VehicleId, b.Status.ToString(), b.PickupAt, b.ReturnAt,
            b.Extras.Select(e => new RentalExtraSelection(e.Type, e.Quantity)).ToList(), b.PickupMileage, b.PickupFuelLevel);
}
