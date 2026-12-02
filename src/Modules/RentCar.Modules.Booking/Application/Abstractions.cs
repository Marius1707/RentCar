using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Bookings.Application;

/// <summary>An interval during which a vehicle is occupied by a booking ([From, Until), buffer included).</summary>
public sealed record BlockedInterval(Guid VehicleId, DateTime From, DateTime Until);

public interface IBookingRepository
{
    Task<Booking?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    void Add(Booking booking);

    /// <summary>Blocking bookings (held, pending, confirmed, active) of the vehicle overlapping [from, until), by pickup.</summary>
    Task<IReadOnlyList<Booking>> ListBlockingForVehicleAsync(Guid vehicleId, DateTime from, DateTime until, CancellationToken cancellationToken = default);

    /// <summary>Whether another blocking booking of the vehicle overlaps [from, until).</summary>
    Task<bool> HasOverlapAsync(Guid vehicleId, DateTime from, DateTime until, Guid? excludeBookingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BlockedInterval>> ListBlockedIntervalsAsync(IReadOnlyCollection<Guid> vehicleIds, DateTime from, DateTime until, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Booking>> ListByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Booking> Items, int TotalCount)> ListAsync(OperatorBookingQuery query, DateTime utcNow, BookingTextMatch? text = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Booking>> ListExpiredHoldsAsync(DateTime utcNow, int max, CancellationToken cancellationToken = default);

    Task<BookingPolicy?> GetPolicyAsync(Guid partnerId, CancellationToken cancellationToken = default);

    void AddPolicy(BookingPolicy policy);

    void AddAudit(BookingAuditEntry entry);

    Task<IReadOnlyList<BookingAuditEntry>> ListAuditAsync(Guid bookingId, CancellationToken cancellationToken = default);

    /// <summary>The journal of every booking, newest first (global audit).</summary>
    Task<(IReadOnlyList<BookingAuditEntry> Items, int TotalCount)> SearchAuditAsync(AuditSearchQuery query, CancellationToken cancellationToken = default);

    /// <summary>The most recent successful execution (not an undo) on the booking.</summary>
    Task<BookingAuditEntry?> GetLastExecutionAsync(Guid bookingId, CancellationToken cancellationToken = default);

    /// <summary>Commits. Overlap (exclusion constraint) and concurrency violations come back as failures.</summary>
    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Company booking policy, or the spec defaults if the company has none.</summary>
public sealed class BookingPolicyProvider(IBookingRepository repository)
{
    public async Task<BookingPolicy> GetAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        await repository.GetPolicyAsync(partnerId, cancellationToken) ?? BookingPolicy.CreateDefault(partnerId);
}

/// <summary>Vehicle availability over the booking calendar (spec §3).</summary>
public sealed class AvailabilityService(
    IBookingRepository repository,
    IFleetDirectory fleet,
    BookingPolicyProvider policies,
    IClock clock)
{
    /// <summary>No other blocking booking overlaps [pickup, return + buffer).</summary>
    public async Task<bool> IsVehicleFreeAsync(Guid vehicleId, DateTime pickupAt, DateTime returnAt, int bufferMinutes, Guid? excludeBookingId, CancellationToken cancellationToken = default) =>
        !await repository.HasOverlapAsync(vehicleId, pickupAt, returnAt.AddMinutes(bufferMinutes), excludeBookingId, cancellationToken);

    /// <summary>Operational vehicles matching the search, with valid RCA/ITP and free on the interval.</summary>
    public async Task<IReadOnlyList<FleetVehicleInfo>> FindFreeVehiclesAsync(FleetVehicleSearch search, DateTime pickupAt, DateTime returnAt, CancellationToken cancellationToken = default)
    {
        var candidates = await fleet.SearchVehiclesAsync(
            search with { DocumentsValidFrom = clock.LocalDate(pickupAt), DocumentsValidTo = clock.LocalDate(returnAt) },
            cancellationToken);
        if (candidates.Count == 0)
        {
            return [];
        }

        var until = new Dictionary<Guid, DateTime>();
        foreach (var partnerId in candidates.Select(c => c.PartnerId).Distinct())
        {
            var policy = await policies.GetAsync(partnerId, cancellationToken);
            until[partnerId] = returnAt.AddMinutes(policy.BufferMinutes);
        }

        var blocked = await repository.ListBlockedIntervalsAsync(
            candidates.Select(c => c.VehicleId).ToList(), pickupAt, until.Values.Max(), cancellationToken);

        return candidates
            .Where(c => !blocked.Any(b => b.VehicleId == c.VehicleId && b.From < until[c.PartnerId] && b.Until > pickupAt))
            .ToList();
    }

    /// <summary>Other free vehicles of the same company and class (proposed when an extension is impossible).</summary>
    public async Task<IReadOnlyList<FleetVehicleInfo>> FindAlternativesAsync(Booking booking, DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        var free = await FindFreeVehiclesAsync(new FleetVehicleSearch { PartnerId = booking.PartnerId, Class = booking.VehicleClass }, from, to, cancellationToken);
        return free.Where(v => v.VehicleId != booking.VehicleId).ToList();
    }
}

/// <summary>Bookings matching a free-text search: by id, or by the clients / vehicles another module found for the text.</summary>
public sealed record BookingTextMatch(string Text, IReadOnlyCollection<Guid> CustomerIds, IReadOnlyCollection<Guid> VehicleIds);

/// <summary>The operator's booking filters, shared by the EF repository and the in-memory one of the tests.</summary>
public static class OperatorBookingFilter
{
    public static IQueryable<Booking> Apply(IQueryable<Booking> bookings, OperatorBookingQuery query, DateTime utcNow, BookingTextMatch? text)
    {
        if (query.PartnerId is { } partnerId) bookings = bookings.Where(b => b.PartnerId == partnerId);
        if (query.Status is { } status) bookings = bookings.Where(b => b.Status == status);
        if (query.VehicleId is { } vehicleId) bookings = bookings.Where(b => b.VehicleId == vehicleId);
        if (query.CustomerId is { } customerId) bookings = bookings.Where(b => b.CustomerId == customerId);
        if (query.From is { } from) bookings = bookings.Where(b => b.ReturnAt >= from);
        if (query.To is { } to) bookings = bookings.Where(b => b.PickupAt <= to);
        if (query.PickupFrom is { } pickupFrom) bookings = bookings.Where(b => b.PickupAt >= pickupFrom);
        if (query.PickupTo is { } pickupTo) bookings = bookings.Where(b => b.PickupAt < pickupTo);
        if (query.ReturnFrom is { } returnFrom) bookings = bookings.Where(b => b.ReturnAt >= returnFrom);
        if (query.ReturnTo is { } returnTo) bookings = bookings.Where(b => b.ReturnAt < returnTo);
        if (query.OverduePickup) bookings = bookings.Where(b => b.Status == BookingStatus.Confirmed && b.PickupAt < utcNow);
        if (query.OverdueReturn) bookings = bookings.Where(b => b.Status == BookingStatus.Active && b.ReturnAt < utcNow);
        if (text is not null)
        {
            var needle = text.Text.Trim().ToLowerInvariant();
            var customers = text.CustomerIds.ToList();
            var vehicles = text.VehicleIds.ToList();
            bookings = bookings.Where(b => b.Id.ToString().Contains(needle) || customers.Contains(b.CustomerId) || vehicles.Contains(b.VehicleId));
        }

        return bookings;
    }
}
