using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Bookings.Domain;
using RentCar.Modules.Bookings.Infrastructure.Persistence;

namespace RentCar.Modules.Bookings.Infrastructure;

/// <summary>For Identity: open bookings (erasure refused while one is open) and the end of the last rental (retention of document photos).</summary>
internal sealed class CustomerBookingActivityProvider(BookingDbContext db) : ICustomerBookingActivity
{
    private static readonly BookingStatus[] Open = [BookingStatus.Draft, BookingStatus.Held, BookingStatus.PendingConfirmation, BookingStatus.Confirmed, BookingStatus.Active];

    public async Task<IReadOnlyList<CustomerBookingActivity>> GetAsync(IReadOnlyCollection<Guid> customerIds, CancellationToken cancellationToken = default)
    {
        var ids = customerIds.ToList();
        var rows = await db.Bookings.AsNoTracking()
            .Where(b => ids.Contains(b.CustomerId))
            .GroupBy(b => b.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                HasOpen = g.Any(b => Open.Contains(b.Status)),
                LastReturn = g.Where(b => b.Status == BookingStatus.Completed).Max(b => (DateTime?)(b.ReturnedAt ?? b.ClosedAt))
            })
            .ToListAsync(cancellationToken);
        return ids.Select(id => rows.FirstOrDefault(r => r.CustomerId == id) is { } r
                ? new CustomerBookingActivity(id, r.HasOpen, r.LastReturn)
                : new CustomerBookingActivity(id, false, null))
            .ToList();
    }
}

/// <summary>Booking's part of a client's data export: the bookings, with prices, charges and audit actions.</summary>
internal sealed class BookingPersonalDataExporter(BookingDbContext db) : IPersonalDataExporter
{
    public string Section => "booking";

    public async Task<object?> ExportAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        var bookings = await db.Bookings.AsNoTracking().Where(b => b.CustomerId == customerId).OrderBy(b => b.CreatedAt).ToListAsync(cancellationToken);
        if (bookings.Count == 0) return null;
        return bookings.Select(b => new
        {
            b.Id, status = b.Status.ToString(), b.PartnerId, b.VehicleId, vehicleClass = b.VehicleClass.ToString(), b.PickupLocationId, b.ReturnLocationId,
            b.PickupAt, b.ReturnAt, b.CreatedAt, b.ConfirmedAt, b.StartedAt, b.ReturnedAt, b.Currency, b.TotalPrice, b.DepositAmount, b.PaidAmount, b.RefundedAmount,
            paymentMethod = b.PaymentMethod?.ToString(), b.PromoCode, b.ContractNumber, b.CancellationReason, b.PickupMileage, b.ReturnMileage,
            extras = b.Extras.Select(e => new { type = e.Type.ToString(), e.Quantity }),
            priceLines = b.PriceLines.Select(l => new { l.Kind, l.Description, l.Amount }),
            charges = b.Charges.Select(c => new { kind = c.Kind.ToString(), c.Description, c.Amount })
        }).ToList();
    }
}
