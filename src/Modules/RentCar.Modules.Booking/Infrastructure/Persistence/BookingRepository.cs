using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Infrastructure.Persistence;

internal sealed class BookingRepository(BookingDbContext db) : IBookingRepository
{
    private static readonly BookingStatus[] Blocking = BookingStatuses.Blocking.ToArray();

    public Task<Booking?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Bookings.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    public void Add(Booking booking) => db.Bookings.Add(booking);

    public async Task<IReadOnlyList<Booking>> ListBlockingForVehicleAsync(Guid vehicleId, DateTime from, DateTime until, CancellationToken cancellationToken = default) =>
        await db.Bookings
            .Where(b => b.VehicleId == vehicleId && Blocking.Contains(b.Status) && b.PickupAt < until && b.BlockedUntil > from)
            .OrderBy(b => b.PickupAt)
            .ToListAsync(cancellationToken);

    public Task<bool> HasOverlapAsync(Guid vehicleId, DateTime from, DateTime until, Guid? excludeBookingId, CancellationToken cancellationToken = default) =>
        db.Bookings.AnyAsync(
            b => b.VehicleId == vehicleId
                 && Blocking.Contains(b.Status)
                 && b.Id != excludeBookingId
                 && b.PickupAt < until
                 && b.BlockedUntil > from,
            cancellationToken);

    public async Task<IReadOnlyList<BlockedInterval>> ListBlockedIntervalsAsync(IReadOnlyCollection<Guid> vehicleIds, DateTime from, DateTime until, CancellationToken cancellationToken = default) =>
        await db.Bookings.AsNoTracking()
            .Where(b => vehicleIds.Contains(b.VehicleId) && Blocking.Contains(b.Status) && b.PickupAt < until && b.BlockedUntil > from)
            .Select(b => new BlockedInterval(b.VehicleId, b.PickupAt, b.BlockedUntil))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Booking>> ListByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default) =>
        await db.Bookings.AsNoTracking()
            .Where(b => b.CustomerId == customerId)
            .OrderByDescending(b => b.PickupAt)
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<Booking> Items, int TotalCount)> ListAsync(OperatorBookingQuery query, DateTime utcNow, BookingTextMatch? text = null, CancellationToken cancellationToken = default)
    {
        var bookings = OperatorBookingFilter.Apply(db.Bookings.AsNoTracking(), query, utcNow, text);

        var total = await bookings.CountAsync(cancellationToken);
        var items = await (query.NewestFirst ? bookings.OrderByDescending(b => b.PickupAt) : bookings.OrderBy(b => b.PickupAt))
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<IReadOnlyList<Booking>> ListExpiredHoldsAsync(DateTime utcNow, int max, CancellationToken cancellationToken = default) =>
        await db.Bookings
            .Where(b => b.Status == BookingStatus.Held && b.HoldExpiresAt <= utcNow)
            .OrderBy(b => b.HoldExpiresAt)
            .Take(max)
            .ToListAsync(cancellationToken);

    public Task<BookingPolicy?> GetPolicyAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        db.Policies.FirstOrDefaultAsync(p => p.PartnerId == partnerId, cancellationToken);

    public void AddPolicy(BookingPolicy policy) => db.Policies.Add(policy);

    public void AddAudit(BookingAuditEntry entry) => db.AuditLog.Add(entry);

    public async Task<IReadOnlyList<BookingAuditEntry>> ListAuditAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        await db.AuditLog.AsNoTracking().Where(a => a.BookingId == bookingId).OrderBy(a => a.PerformedAt).ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<BookingAuditEntry> Items, int TotalCount)> SearchAuditAsync(AuditSearchQuery query, CancellationToken cancellationToken = default)
    {
        var entries = query.Apply(db.AuditLog.AsNoTracking());
        var total = await entries.CountAsync(cancellationToken);
        var items = await entries.OrderByDescending(a => a.PerformedAt).ThenByDescending(a => a.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public Task<BookingAuditEntry?> GetLastExecutionAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        db.AuditLog
            .Where(a => a.BookingId == bookingId && a.Kind == AuditEntryKind.Execute && a.Succeeded)
            .OrderByDescending(a => a.PerformedAt).ThenByDescending(a => a.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return BookingErrors.ConcurrencyConflict;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            // Another booking of the same vehicle got the interval first (race between two requests).
            db.ChangeTracker.Clear();
            return BookingErrors.VehicleNotAvailable();
        }
    }
}
