using RentCar.Modules.Reporting.Domain.Calculations;
using RentCar.Modules.Reporting.Domain.ReadModel;

namespace RentCar.Modules.Reporting.Application;

/// <summary>Bound from <c>Reporting</c>.</summary>
public sealed class ReportingOptions
{
    public const string SectionName = "Reporting";

    public string Currency { get; set; } = "MDL";

    /// <summary>Maintenance cost / revenue (%) from which a vehicle is a candidate for sale.</summary>
    public decimal SaleCandidateCostRatioPercent { get; set; } = 60m;

    /// <summary>How long the dashboard figures are cached (invalidated earlier by relevant events).</summary>
    public double DashboardCacheMinutes { get; set; } = 5;

    /// <summary>Documents expiring within this many days count as "expiring" on the dashboard.</summary>
    public int DocumentExpiryWarningDays { get; set; } = 30;

    /// <summary>Default report period when none is given: the last N days.</summary>
    public int DefaultPeriodDays { get; set; } = 30;

    public int MaxPeriodDays { get; set; } = 1100;

    public int MaxDailyBuckets { get; set; } = 400;

    /// <summary>Rebuild the read model at start-up when it is empty (first run with existing data).</summary>
    public bool RebuildOnStartupWhenEmpty { get; set; } = true;

    public WeeklyReportOptions Weekly { get; set; } = new();
}

public sealed class WeeklyReportOptions
{
    public bool Enabled { get; set; } = true;

    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Monday;

    /// <summary>Local hour (platform time zone) from which the report of the previous week is sent.</summary>
    public int Hour { get; set; } = 7;

    public double CheckIntervalMinutes { get; set; } = 15;
}

/// <summary>
/// Reporting's read model. Queries are composed on <see cref="IQueryable{T}"/> (the same code runs on EF Core and on the
/// in-memory store of the tests) and executed with <see cref="ToListAsync{T}"/>.
/// </summary>
internal interface IReportingStore
{
    IQueryable<BookingFact> Bookings { get; }

    IQueryable<VehicleFact> Vehicles { get; }

    IQueryable<VehicleStatusChange> StatusChanges { get; }

    IQueryable<CashMovement> CashMovements { get; }

    IQueryable<InvoiceFact> Invoices { get; }

    IQueryable<DamageFact> Damages { get; }

    IQueryable<WorkOrderFact> WorkOrders { get; }

    IQueryable<DocumentFact> Documents { get; }

    IQueryable<ScheduledReportRun> Runs { get; }

    Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default);

    void Add<T>(T entity) where T : class;

    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Rebuild: replaces the projections with the snapshot in one transaction. The vehicle status history (only known from
    /// events) and the scheduled-report log are kept.
    /// </summary>
    Task ReplaceAllAsync(ReadModelSnapshot snapshot, CancellationToken cancellationToken = default);
}

internal static class ReportingStoreExtensions
{
    public static async Task<T?> FirstOrDefaultAsync<T>(this IReportingStore store, IQueryable<T> query, CancellationToken cancellationToken = default) where T : class =>
        (await store.ToListAsync(query.Take(1), cancellationToken)).FirstOrDefault();
}

public sealed record ReadModelSnapshot(
    IReadOnlyList<BookingFact> Bookings,
    IReadOnlyList<VehicleFact> Vehicles,
    IReadOnlyList<CashMovement> CashMovements,
    IReadOnlyList<InvoiceFact> Invoices,
    IReadOnlyList<DamageFact> Damages,
    IReadOnlyList<WorkOrderFact> WorkOrders,
    IReadOnlyList<DocumentFact> Documents);

/// <summary>Filters every report and the dashboard accept. <see cref="PartnerId"/> null = all companies (Admin only — enforced by the tenant proxy).</summary>
public sealed record ReportScope(Guid? PartnerId, Guid? LocationId = null, VehicleClass? VehicleClass = null, Guid? VehicleId = null)
{
    public static readonly ReportScope Global = new((Guid?)null);

    public bool FiltersVehicles => LocationId is not null || VehicleClass is not null || VehicleId is not null;
}

/// <summary>The scope filters applied to the read model (one place, used by every report and the dashboard).</summary>
internal static class ScopedQueries
{
    /// <summary>Vehicles of the scope: company, current location, class, vehicle.</summary>
    public static IQueryable<VehicleFact> In(this IQueryable<VehicleFact> vehicles, ReportScope scope) =>
        vehicles.Where(v =>
            (scope.PartnerId == null || v.PartnerId == scope.PartnerId) &&
            (scope.LocationId == null || v.LocationId == scope.LocationId) &&
            (scope.VehicleClass == null || v.Class == scope.VehicleClass) &&
            (scope.VehicleId == null || v.Id == scope.VehicleId));

    /// <summary>Bookings of the scope: company, pickup location, booked class, vehicle.</summary>
    public static IQueryable<BookingFact> In(this IQueryable<BookingFact> bookings, ReportScope scope) =>
        bookings.Where(b =>
            (scope.PartnerId == null || b.PartnerId == scope.PartnerId) &&
            (scope.LocationId == null || b.PickupLocationId == scope.LocationId) &&
            (scope.VehicleClass == null || b.VehicleClass == scope.VehicleClass) &&
            (scope.VehicleId == null || b.VehicleId == scope.VehicleId));

    public static IQueryable<BookingFact> ClosedBetween(this IQueryable<BookingFact> bookings, DateTime fromUtc, DateTime toUtc) =>
        bookings.Where(b => b.ClosedAt != null && b.ClosedAt >= fromUtc && b.ClosedAt < toUtc);

    public static IQueryable<BookingFact> PickingUpBetween(this IQueryable<BookingFact> bookings, DateTime fromUtc, DateTime toUtc) =>
        bookings.Where(b => b.PickupAt >= fromUtc && b.PickupAt < toUtc);

    /// <summary>Bookings that hold one of the vehicles during [from, to) (occupancy).</summary>
    public static IQueryable<BookingFact> OccupyingBetween(this IQueryable<BookingFact> bookings, IReadOnlyCollection<Guid> vehicleIds, DateTime fromUtc, DateTime toUtc) =>
        bookings.Where(b => vehicleIds.Contains(b.VehicleId) &&
                            (b.Status == BookingStatusNames.Confirmed || b.Status == BookingStatusNames.Active || b.Status == BookingStatusNames.Completed) &&
                            b.PickupAt < toUtc && b.ReturnAt > fromUtc);

    /// <summary>Damages, work orders … are filtered by company; with a location / class / vehicle filter, by the vehicles of the scope.</summary>
    public static async Task<HashSet<Guid>?> VehicleFilterAsync(this IReportingStore store, ReportScope scope, CancellationToken ct) =>
        scope.FiltersVehicles
            ? (await store.ToListAsync(store.Vehicles.In(scope).Select(v => v.Id), ct)).ToHashSet()
            : null;
}

/// <summary>Names for ids from other modules (partners, locations, customers), cached for one request.</summary>
internal interface IReportLabels
{
    Task<string> PartnerAsync(Guid? partnerId, CancellationToken ct = default);

    Task<string> LocationAsync(Guid? locationId, CancellationToken ct = default);

    Task<string> CustomerAsync(Guid? customerId, CancellationToken ct = default);
}

internal sealed class ReportLabels(IPartnerDirectory partners, ICustomerDirectory customers) : IReportLabels
{
    private readonly Dictionary<Guid, string> _partners = [];
    private readonly Dictionary<Guid, string> _locations = [];
    private readonly Dictionary<Guid, string> _customers = [];

    public async Task<string> PartnerAsync(Guid? partnerId, CancellationToken ct = default)
    {
        if (partnerId is not { } id) return "Toate firmele";
        if (_partners.TryGetValue(id, out var name)) return name;
        return _partners[id] = (await partners.GetPartnerAsync(id, ct))?.Name ?? Short(id);
    }

    public async Task<string> LocationAsync(Guid? locationId, CancellationToken ct = default)
    {
        if (locationId is not { } id) return "(fără locație)";
        if (_locations.TryGetValue(id, out var name)) return name;
        var location = await partners.GetLocationAsync(id, ct);
        return _locations[id] = location is null ? Short(id) : $"{location.Name}, {location.City}";
    }

    public async Task<string> CustomerAsync(Guid? customerId, CancellationToken ct = default)
    {
        if (customerId is not { } id) return "(client necunoscut)";
        if (_customers.TryGetValue(id, out var name)) return name;
        var customer = await customers.GetCustomerAsync(id, ct);
        return _customers[id] = customer is null ? Short(id) : $"{customer.FullName} <{customer.Email}>";
    }

    private static string Short(Guid id) => id.ToString()[..8];
}

/// <summary>Romanian labels for the shared vocabulary.</summary>
internal static class ReportNames
{
    public static string Extra(string type) => type switch
    {
        nameof(ExtraType.ChildSeat) => "Scaun copil",
        nameof(ExtraType.Gps) => "GPS",
        nameof(ExtraType.AdditionalDriver) => "Șofer suplimentar",
        nameof(ExtraType.FullInsurance) => "Asigurare completă",
        nameof(ExtraType.UnlimitedKm) => "Km nelimitați",
        nameof(ExtraType.OneWayDropOff) => "Predare în altă locație",
        nameof(ExtraType.AddressDelivery) => "Livrare la adresă",
        nameof(ExtraType.WinterEquipment) => "Echipament de iarnă",
        nameof(ExtraType.RoofRack) => "Portbagaj de acoperiș",
        nameof(ExtraType.WifiHotspot) => "Hotspot Wi-Fi",
        nameof(ExtraType.CrossBorderPermit) => "Permis transfrontalier",
        nameof(ExtraType.YoungDriverFee) => "Taxă șofer tânăr",
        _ => "Altele"
    };

    public static string Granularity(Granularity granularity) => granularity switch
    {
        Domain.Calculations.Granularity.Day => "zi",
        Domain.Calculations.Granularity.Week => "săptămână",
        _ => "lună"
    };
}
