using RentCar.Modules.Reporting.Domain.Calculations;
using RentCar.Modules.Reporting.Domain.Documents;
using RentCar.Modules.Reporting.Domain.ReadModel;

namespace RentCar.Modules.Reporting.Application.Reports;

/// <summary>Revenue recognised in a period: a closed booking, or a late damage charged separately.</summary>
internal sealed record RevenueEntry(Guid PartnerId, Guid VehicleId, VehicleClass? Class, Guid? LocationId, Guid? BookingId, DateTime At, RevenueBreakdown Amounts)
{
    public bool Matches(ReportScope scope) =>
        (scope.PartnerId is null || PartnerId == scope.PartnerId) &&
        (scope.LocationId is null || LocationId == scope.LocationId) &&
        (scope.VehicleClass is null || Class == scope.VehicleClass) &&
        (scope.VehicleId is null || VehicleId == scope.VehicleId);
}

/// <summary>Queries and figures shared by several reports and the dashboard.</summary>
internal static class ReportFigures
{
    /// <summary>Revenue recognised in [from, to) for the scope (bookings closed + late damages charged), with the vehicles involved.</summary>
    public static async Task<(IReadOnlyList<RevenueEntry> Entries, IReadOnlyDictionary<Guid, VehicleFact> Vehicles)> CollectRevenueAsync(
        IReportingStore store, ReportScope scope, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var bookings = await store.ToListAsync(store.Bookings.In(scope).ClosedBetween(fromUtc, toUtc), ct);
        var damages = await store.ToListAsync(store.Damages.Where(d =>
            d.IsLate && d.Status == DamageStatusNames.Charged &&
            d.ApprovedAt != null && d.ApprovedAt >= fromUtc && d.ApprovedAt < toUtc &&
            (scope.PartnerId == null || d.PartnerId == scope.PartnerId) &&
            (scope.VehicleId == null || d.VehicleId == scope.VehicleId)), ct);

        var damageBookingIds = damages.Where(d => d.BookingId != null).Select(d => d.BookingId!.Value).Distinct().ToList();
        var damageBookings = damageBookingIds.Count == 0
            ? []
            : (await store.ToListAsync(store.Bookings.Where(b => damageBookingIds.Contains(b.Id)), ct)).ToDictionary(b => b.Id);

        var vehicleIds = bookings.Select(b => b.VehicleId).Concat(damages.Select(d => d.VehicleId)).Distinct().ToList();
        var vehicles = vehicleIds.Count == 0
            ? new Dictionary<Guid, VehicleFact>()
            : (await store.ToListAsync(store.Vehicles.Where(v => vehicleIds.Contains(v.Id)), ct)).ToDictionary(v => v.Id);

        var entries = new List<RevenueEntry>();
        foreach (var b in bookings)
        {
            var amounts = RevenueCalculator.ForBooking(b);
            if (amounts.IsZero || RevenueCalculator.RecognisedAt(b) is not { } at) continue;
            entries.Add(new RevenueEntry(b.PartnerId, b.VehicleId, b.VehicleClass ?? vehicles.GetValueOrDefault(b.VehicleId)?.Class,
                b.PickupLocationId ?? vehicles.GetValueOrDefault(b.VehicleId)?.LocationId, b.Id, at, amounts));
        }

        foreach (var d in damages)
        {
            if (RevenueCalculator.RecognisedAt(d) is not { } at) continue;
            var booking = d.BookingId is { } id ? damageBookings.GetValueOrDefault(id) : null;
            var vehicle = vehicles.GetValueOrDefault(d.VehicleId);
            var entry = new RevenueEntry(d.PartnerId, d.VehicleId, booking?.VehicleClass ?? vehicle?.Class,
                booking?.PickupLocationId ?? vehicle?.LocationId, d.BookingId, at, RevenueCalculator.ForLateDamage(d));
            if (entry.Matches(scope)) entries.Add(entry);
        }

        return (entries, vehicles);
    }

    /// <summary>Money actually moved for the scope's company in [from, to): payments + deposit captures − refunds.</summary>
    public static async Task<decimal> CollectCashAsync(IReportingStore store, ReportScope scope, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var movements = await store.ToListAsync(store.CashMovements.Where(c =>
            (scope.PartnerId == null || c.PartnerId == scope.PartnerId) && c.OccurredAt >= fromUtc && c.OccurredAt < toUtc), ct);
        if (scope.LocationId is not null || scope.VehicleClass is not null || scope.VehicleId is not null)
        {
            var ids = movements.Select(m => m.BookingId).Distinct().ToList();
            var inScope = (await store.ToListAsync(store.Bookings.In(scope).Where(b => ids.Contains(b.Id)).Select(b => b.Id), ct)).ToHashSet();
            movements = movements.Where(m => inScope.Contains(m.BookingId)).ToList();
        }

        return movements.Sum(m => m.SignedAmount);
    }

    /// <summary>Vehicles of the scope present in the fleet at some point of [from, to).</summary>
    public static Task<List<VehicleFact>> FleetAsync(IReportingStore store, ReportScope scope, DateTime fromUtc, DateTime toUtc, CancellationToken ct) =>
        store.ToListAsync(store.Vehicles.In(scope).Where(v => v.RegisteredAt < toUtc && (v.DecommissionedAt == null || v.DecommissionedAt > fromUtc)), ct);

    /// <summary>Days each vehicle spent in service (InService) within [from, to), from the status history.</summary>
    public static IReadOnlyDictionary<Guid, double> ServiceDays(IEnumerable<VehicleStatusChange> changes, DateTime fromUtc, DateTime toUtc, DateTime nowUtc)
    {
        var end = toUtc < nowUtc ? toUtc : nowUtc;
        var result = new Dictionary<Guid, double>();
        foreach (var vehicle in changes.GroupBy(c => c.VehicleId))
        {
            var ordered = vehicle.OrderBy(c => c.OccurredAt).ToList();
            var hours = 0d;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].ToStatus != VehicleStatusNames.InService) continue;
                var until = i + 1 < ordered.Count ? ordered[i + 1].OccurredAt : end;
                hours += new Interval(ordered[i].OccurredAt, until).Intersect(fromUtc, end)?.Hours ?? 0;
            }

            // In service since before the first change we know of.
            if (ordered.Count > 0 && ordered[0].FromStatus == VehicleStatusNames.InService)
            {
                hours += new Interval(DateTime.MinValue, ordered[0].OccurredAt).Intersect(fromUtc, end)?.Hours ?? 0;
            }

            result[vehicle.Key] = Math.Round(hours / 24, 1);
        }

        return result;
    }

    // ---- Table helpers ----

    public static readonly ReportColumn[] RevenueColumns =
    [
        new("bookings", "Rezervări", ColumnType.Integer),
        new("rental", "Închirieri", ColumnType.Money),
        new("extras", "Extra-uri", ColumnType.Money),
        new("fees", "Taxe", ColumnType.Money),
        new("damages", "Daune", ColumnType.Money),
        new("penalties", "Penalizări", ColumnType.Money),
        new("refunds", "Rambursări", ColumnType.Money),
        new("net", "Venit net", ColumnType.Money)
    ];

    public static object?[] RevenueCells(int bookings, RevenueBreakdown r) =>
        [bookings, R(r.Rental), R(r.Extras), R(r.Fees), R(r.Damages), R(r.Penalties), R(r.Refunds), R(r.Net)];

    public static decimal R(decimal amount) => ReportMoney.Round(amount);

    public static decimal H(double hours) => Math.Round((decimal)hours, 1, MidpointRounding.AwayFromZero);

    public static ReportKpi Money(string key, string label, decimal value) => new(key, label, R(value), ColumnType.Money);

    public static ReportKpi Percent(string key, string label, decimal value) => new(key, label, value, ColumnType.Percent);

    public static ReportKpi Count(string key, string label, decimal value) => new(key, label, value, ColumnType.Integer);
}
