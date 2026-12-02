using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Bookings.Domain;
using RentCar.Modules.Bookings.Infrastructure.Persistence;

namespace RentCar.Modules.Bookings.Infrastructure;

/// <summary>Snapshot of every booking, for rebuilding Reporting's read model (Shared <see cref="IBookingReportingSource"/>).</summary>
internal sealed class BookingReportingSource(BookingDbContext dbContext) : IBookingReportingSource
{
    public async Task<IReadOnlyList<BookingSnapshot>> ListBookingsAsync(CancellationToken cancellationToken = default) =>
        (await dbContext.Bookings.AsNoTracking().ToListAsync(cancellationToken))
        .Select(b => new BookingSnapshot(
            b.Id, b.PartnerId, b.CustomerId, b.VehicleId, b.VehicleClass, b.PickupLocationId, b.ReturnLocationId, b.PickupAt, b.ReturnAt,
            b.Status.ToString(), b.CreatedAt, b.ClosedAt ?? b.StartedAt ?? b.ConfirmedAt ?? b.UpdatedAt ?? b.CreatedAt,
            b.ConfirmedAt, b.StartedAt, b.ClosedAt, b.Currency, b.TotalPrice, b.PaidAmount, b.RefundedAmount,
            b.PriceLines.Where(l => l.Kind != "Deposit").Select(l => new BookingLine(l.Kind, l.Description, l.Amount, l.Code)).ToList(),
            b.Charges.Select(c => new BookingLine(c.Kind.ToString(), c.Description, c.Amount)).ToList(),
            b.Extras.Select(e => new RentalExtraSelection(e.Type, e.Quantity)).ToList()))
        .ToList();
}
