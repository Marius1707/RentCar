using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Payments.Domain;
using RentCar.Modules.Payments.Infrastructure.Persistence;

namespace RentCar.Modules.Payments.Infrastructure;

/// <summary>Implements the Shared <see cref="IRevenueDirectory"/>: money received for the bookings, minus what was refunded.</summary>
internal sealed class RevenueDirectory(PaymentsDbContext db) : IRevenueDirectory
{
    private static readonly PaymentStatus[] Collected = [PaymentStatus.Completed, PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded];

    public async Task<decimal> GetCollectedRevenueAsync(IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken = default)
    {
        if (bookingIds.Count == 0) return 0m;

        var ids = bookingIds.ToList();
        return await db.Payments
            .Where(p => ids.Contains(p.BookingId) && Collected.Contains(p.Status))
            .SumAsync(p => p.Amount - p.RefundedAmount, cancellationToken);
    }
}
