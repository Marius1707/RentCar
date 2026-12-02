using RentCar.Modules.Reporting.Domain.Calculations;
using RentCar.Modules.Reporting.Domain.Documents;
using RentCar.Modules.Reporting.Domain.ReadModel;
using static RentCar.Modules.Reporting.Application.Reports.ReportFigures;

namespace RentCar.Modules.Reporting.Application.Reports;

// The concrete reports (Bridge refined abstractions / Template Method subclasses): each one overrides only
// CollectDataAsync and Aggregate. Names from other modules are resolved while collecting, so Aggregate is pure.

// =====================================================================================================================
// Fleet occupancy (%) per day / week / month, per vehicle and per class
// =====================================================================================================================

internal sealed record OccupancyData(IReadOnlyList<VehicleFact> Vehicles, IReadOnlyList<BookingFact> Bookings, IReadOnlyDictionary<Guid, string> Locations);

internal sealed class OccupancyReport(IReportExporter exporter, ReportContext context) : ReportGenerator<OccupancyData>(exporter, context)
{
    public override ReportKind Kind => ReportKind.Occupancy;

    public override string Title => "Ocuparea flotei";

    protected override async Task<OccupancyData> CollectDataAsync(ReportParameters p, ReportPeriod period, CancellationToken ct)
    {
        var store = Context.Store;
        var vehicles = await FleetAsync(store, p.Scope, period.FromUtc, period.ToUtc, ct);
        var ids = vehicles.Select(v => v.Id).ToList();
        var bookings = ids.Count == 0 ? [] : await store.ToListAsync(store.Bookings.OccupyingBetween(ids, period.FromUtc, period.ToUtc), ct);
        var locations = new Dictionary<Guid, string>();
        foreach (var locationId in vehicles.Select(v => v.LocationId).Distinct())
        {
            locations[locationId] = await Context.Labels.LocationAsync(locationId, ct);
        }

        return new OccupancyData(vehicles, bookings, locations);
    }

    protected override ReportBody Aggregate(OccupancyData data, ReportParameters p, ReportPeriod period)
    {
        var total = OccupancyCalculator.ForFleet(data.Vehicles, data.Bookings, period.FromUtc, period.ToUtc);

        var columns = new ReportColumn[]
        {
            new("period", "Perioada"), new("vehicles", "Vehicule", ColumnType.Integer),
            new("availableHours", "Ore disponibile", ColumnType.Number), new("occupiedHours", "Ore ocupate", ColumnType.Number),
            new("occupancy", "Ocupare %", ColumnType.Percent)
        };
        var byPeriod = period.Buckets(p.Granularity).Select(bucket =>
        {
            var vehicles = data.Vehicles.Where(v => OccupancyCalculator.ForVehicle(v, [], bucket.FromUtc, bucket.ToUtc).AvailableHours > 0).ToList();
            var result = OccupancyCalculator.ForFleet(vehicles, data.Bookings, bucket.FromUtc, bucket.ToUtc);
            return (IReadOnlyList<object?>)[bucket.Label, vehicles.Count, H(result.AvailableHours), H(result.OccupiedHours), result.Percent];
        }).ToList();

        var perVehicle = data.Vehicles
            .Select(v => (Vehicle: v, Result: OccupancyCalculator.ForVehicle(v, data.Bookings, period.FromUtc, period.ToUtc)))
            .OrderByDescending(x => x.Result.Percent).ThenBy(x => x.Vehicle.RegistrationNumber)
            .Select(x => (IReadOnlyList<object?>)[
                x.Vehicle.Label, x.Vehicle.Class.ToString(), data.Locations.GetValueOrDefault(x.Vehicle.LocationId, "-"),
                H(x.Result.AvailableHours), H(x.Result.OccupiedHours), x.Result.Percent])
            .ToList();

        var perClass = data.Vehicles.GroupBy(v => v.Class).OrderBy(g => g.Key)
            .Select(g =>
            {
                var result = OccupancyCalculator.ForFleet(g, data.Bookings, period.FromUtc, period.ToUtc);
                return (IReadOnlyList<object?>)[g.Key.ToString(), g.Count(), H(result.AvailableHours), H(result.OccupiedHours), result.Percent];
            }).ToList();

        return new ReportBody(
            [
                Percent("occupancy", "Ocupare medie", total.Percent),
                Count("vehicles", "Vehicule în flotă", data.Vehicles.Count),
                new ReportKpi("occupiedDays", "Zile ocupate", H(total.OccupiedHours / 24), ColumnType.Number),
                new ReportKpi("availableDays", "Zile disponibile", H(total.AvailableHours / 24), ColumnType.Number)
            ],
            [
                new ReportSection("byPeriod", $"Ocupare pe {ReportNames.Granularity(p.Granularity)}", columns, byPeriod,
                    ["Total", data.Vehicles.Count, H(total.AvailableHours), H(total.OccupiedHours), total.Percent]),
                new ReportSection("byVehicle", "Ocupare pe vehicul",
                [
                    new("vehicle", "Vehicul"), new("class", "Clasa"), new("location", "Locația"),
                    new("availableHours", "Ore disponibile", ColumnType.Number), new("occupiedHours", "Ore ocupate", ColumnType.Number),
                    new("occupancy", "Ocupare %", ColumnType.Percent)
                ], perVehicle),
                new ReportSection("byClass", "Ocupare pe clasă",
                [
                    new("class", "Clasa"), new("vehicles", "Vehicule", ColumnType.Integer), new("availableHours", "Ore disponibile", ColumnType.Number),
                    new("occupiedHours", "Ore ocupate", ColumnType.Number), new("occupancy", "Ocupare %", ColumnType.Percent)
                ], perClass)
            ],
            ["Ocupare = orele rezervate ferm (rezervări confirmate, active sau încheiate, intervalul ridicare – returnare) / orele în care vehiculele au fost în flotă."]);
    }
}

// =====================================================================================================================
// Revenue per vehicle / class / location / company (rentals, extras, fees, damages, penalties, minus refunds)
// =====================================================================================================================

internal sealed record RevenueData(
    IReadOnlyList<RevenueEntry> Entries,
    IReadOnlyDictionary<Guid, VehicleFact> Vehicles,
    IReadOnlyDictionary<string, string> GroupNames,
    decimal Cash);

internal sealed class RevenueReport(IReportExporter exporter, ReportContext context) : ReportGenerator<RevenueData>(exporter, context)
{
    public override ReportKind Kind => ReportKind.Revenue;

    public override string Title => "Venituri";

    protected override async Task<RevenueData> CollectDataAsync(ReportParameters p, ReportPeriod period, CancellationToken ct)
    {
        var (entries, vehicles) = await CollectRevenueAsync(Context.Store, p.Scope, period.FromUtc, period.ToUtc, ct);
        var names = new Dictionary<string, string>();
        foreach (var key in entries.Select(e => GroupKey(e, p.GroupBy)).Distinct())
        {
            names[key] = p.GroupBy switch
            {
                RevenueGrouping.Vehicle => Guid.TryParse(key, out var v) && vehicles.TryGetValue(v, out var vehicle) ? vehicle.Label : key,
                RevenueGrouping.Location => await Context.Labels.LocationAsync(Guid.TryParse(key, out var l) ? l : null, ct),
                RevenueGrouping.Partner => await Context.Labels.PartnerAsync(Guid.Parse(key), ct),
                _ => key
            };
        }

        var cash = await CollectCashAsync(Context.Store, p.Scope, period.FromUtc, period.ToUtc, ct);
        return new RevenueData(entries, vehicles, names, cash);
    }

    protected override ReportBody Aggregate(RevenueData data, ReportParameters p, ReportPeriod period)
    {
        var total = RevenueBreakdown.Sum(data.Entries.Select(e => e.Amounts));
        var bookings = data.Entries.Where(e => e.BookingId != null).Select(e => e.BookingId).Distinct().Count();

        var groupTitle = p.GroupBy switch
        {
            RevenueGrouping.Vehicle => "Vehicul",
            RevenueGrouping.Class => "Clasa",
            RevenueGrouping.Location => "Locația",
            _ => "Firma"
        };
        var groups = data.Entries
            .GroupBy(e => GroupKey(e, p.GroupBy))
            .Select(g => (Name: data.GroupNames.GetValueOrDefault(g.Key, g.Key), Bookings: g.Select(e => e.BookingId).Where(id => id != null).Distinct().Count(),
                Amounts: RevenueBreakdown.Sum(g.Select(e => e.Amounts))))
            .OrderByDescending(g => g.Amounts.Net).ThenBy(g => g.Name)
            .Select(g => (IReadOnlyList<object?>)[g.Name, .. RevenueCells(g.Bookings, g.Amounts)])
            .ToList();

        var buckets = period.Buckets(p.Granularity);
        var byPeriod = buckets.Select(bucket =>
        {
            var inBucket = data.Entries.Where(e => e.At >= bucket.FromUtc && e.At < bucket.ToUtc).ToList();
            return (IReadOnlyList<object?>)[bucket.Label, .. RevenueCells(inBucket.Select(e => e.BookingId).Where(id => id != null).Distinct().Count(), RevenueBreakdown.Sum(inBucket.Select(e => e.Amounts)))];
        }).ToList();

        return new ReportBody(
            [
                Money("netRevenue", "Venit net", total.Net),
                Money("grossRevenue", "Venit brut", total.Gross),
                Money("rental", "Închirieri", total.Rental),
                Money("extras", "Extra-uri", total.Extras),
                Money("fees", "Taxe", total.Fees),
                Money("damages", "Daune", total.Damages),
                Money("penalties", "Penalizări", total.Penalties),
                Money("refunds", "Rambursări", total.Refunds),
                Count("bookings", "Rezervări încheiate", bookings),
                Money("cashCollected", "Încasat (plăți − rambursări)", data.Cash)
            ],
            [
                new ReportSection("byGroup", $"Venit pe {groupTitle.ToLowerInvariant()}", [new("name", groupTitle), .. RevenueColumns], groups,
                    ["Total", .. RevenueCells(bookings, total)]),
                new ReportSection("byPeriod", $"Venit pe {ReportNames.Granularity(p.Granularity)}", [new("period", "Perioada"), .. RevenueColumns], byPeriod)
            ],
            [
                "Venitul e recunoscut la închiderea rezervării: încheiată (închiriere, extra-uri, taxe, daune), anulată / neprezentare (penalizarea), respinsă (0).",
                "Rambursările apar separat: suma rambursată e arătată la închirieri și scăzută la rambursări (ex. prelungire anulată, anulare cu penalizare).",
                "Daunele constatate după închidere sunt recunoscute la facturare. „Încasat” = plăți + garanții reținute − rambursări din perioadă."
            ]);
    }

    private static string GroupKey(RevenueEntry e, RevenueGrouping groupBy) => groupBy switch
    {
        RevenueGrouping.Vehicle => e.VehicleId.ToString(),
        RevenueGrouping.Class => e.Class?.ToString() ?? "-",
        RevenueGrouping.Location => e.LocationId?.ToString() ?? "-",
        _ => e.PartnerId.ToString()
    };
}

// =====================================================================================================================
// Maintenance costs and cost / revenue per vehicle (candidates for sale)
// =====================================================================================================================

internal sealed record MaintenanceCostData(
    IReadOnlyList<VehicleFact> Vehicles,
    IReadOnlyList<WorkOrderFact> WorkOrders,
    IReadOnlyList<RevenueEntry> Revenue,
    IReadOnlyDictionary<Guid, double> ServiceDays);

internal sealed class MaintenanceCostReport(IReportExporter exporter, ReportContext context) : ReportGenerator<MaintenanceCostData>(exporter, context)
{
    public override ReportKind Kind => ReportKind.MaintenanceCosts;

    public override string Title => "Costuri de întreținere";

    protected override async Task<MaintenanceCostData> CollectDataAsync(ReportParameters p, ReportPeriod period, CancellationToken ct)
    {
        var store = Context.Store;
        var vehicles = await FleetAsync(store, p.Scope, period.FromUtc, period.ToUtc, ct);
        var ids = vehicles.Select(v => v.Id).ToList();
        var workOrders = ids.Count == 0 ? [] : await store.ToListAsync(store.WorkOrders.Where(o => ids.Contains(o.VehicleId) && o.ClosedAt >= period.FromUtc && o.ClosedAt < period.ToUtc), ct);
        var scope = p.Scope with { LocationId = null, VehicleClass = null }; // revenue of the scope's vehicles, wherever they were rented
        var (revenue, _) = await CollectRevenueAsync(store, scope, period.FromUtc, period.ToUtc, ct);
        var changes = ids.Count == 0 ? [] : await store.ToListAsync(store.StatusChanges.Where(c => ids.Contains(c.VehicleId) && c.OccurredAt < period.ToUtc), ct);
        return new MaintenanceCostData(vehicles, workOrders, revenue.Where(r => ids.Contains(r.VehicleId)).ToList(), ServiceDays(changes, period.FromUtc, period.ToUtc, Context.Clock.UtcNow));
    }

    protected override ReportBody Aggregate(MaintenanceCostData data, ReportParameters p, ReportPeriod period)
    {
        var threshold = Context.Options.SaleCandidateCostRatioPercent;
        var rows = data.Vehicles
            .Select(v =>
            {
                var orders = data.WorkOrders.Where(o => o.VehicleId == v.Id).ToList();
                var cost = new CostRevenue(orders.Sum(o => o.TotalCost), RevenueBreakdown.Sum(data.Revenue.Where(r => r.VehicleId == v.Id).Select(r => r.Amounts)).Net);
                return (Vehicle: v, Orders: orders.Count, Cost: cost, Days: data.ServiceDays.GetValueOrDefault(v.Id));
            })
            .OrderByDescending(x => x.Cost.IsSaleCandidate(threshold)).ThenByDescending(x => x.Cost.RatioPercent ?? (x.Cost.Cost > 0 ? decimal.MaxValue : 0m)).ThenByDescending(x => x.Cost.Cost)
            .ToList();

        var totalCost = rows.Sum(x => x.Cost.Cost);
        var totalRevenue = rows.Sum(x => x.Cost.Revenue);
        var candidates = rows.Count(x => x.Cost.IsSaleCandidate(threshold));

        var byKind = data.WorkOrders.GroupBy(o => o.Kind).OrderByDescending(g => g.Sum(o => o.TotalCost))
            .Select(g => (IReadOnlyList<object?>)[g.Key, g.Count(), R(g.Sum(o => o.TotalCost)), R(g.Average(o => o.TotalCost))])
            .ToList();

        return new ReportBody(
            [
                Money("maintenanceCost", "Cost total întreținere", totalCost),
                Money("revenue", "Venit net al vehiculelor", totalRevenue),
                Percent("costToRevenue", "Cost / venit", ReportMoney.Percent(totalCost, totalRevenue)),
                Count("workOrders", "Ordine de lucru închise", data.WorkOrders.Count),
                Count("saleCandidates", "Vehicule candidate la vânzare", candidates)
            ],
            [
                new ReportSection("byVehicle", "Cost / venit pe vehicul",
                [
                    new("vehicle", "Vehicul"), new("class", "Clasa"), new("workOrders", "Ordine", ColumnType.Integer),
                    new("serviceDays", "Zile în service", ColumnType.Number), new("cost", "Cost întreținere", ColumnType.Money),
                    new("revenue", "Venit net", ColumnType.Money), new("costToRevenue", "Cost / venit %", ColumnType.Percent),
                    new("saleCandidate", "Candidată la vânzare")
                ],
                rows.Select(x => (IReadOnlyList<object?>)[
                    x.Vehicle.Label, x.Vehicle.Class.ToString(), x.Orders, (decimal)Math.Round(x.Days, 1), R(x.Cost.Cost), R(x.Cost.Revenue),
                    x.Cost.RatioPercent, x.Cost.IsSaleCandidate(threshold) ? "DA" : "nu"]).ToList(),
                ["Total", "", data.WorkOrders.Count, null, R(totalCost), R(totalRevenue), ReportMoney.Percent(totalCost, totalRevenue), candidates.ToString()]),
                new ReportSection("byKind", "Cost pe tip de lucrare",
                [
                    new("kind", "Tip"), new("workOrders", "Ordine", ColumnType.Integer), new("cost", "Cost", ColumnType.Money), new("average", "Cost mediu", ColumnType.Money)
                ], byKind)
            ],
            [$"Candidată la vânzare: costul întreținerii ≥ {threshold} % din venitul net al vehiculului în perioadă (sau costuri fără venit)."]);
    }
}

// =====================================================================================================================
// Damages per client and per vehicle (count, cost, recovered)
// =====================================================================================================================

internal sealed record DamageData(
    IReadOnlyList<DamageFact> Damages,
    IReadOnlyDictionary<Guid, string> Customers,
    IReadOnlyDictionary<Guid, VehicleFact> Vehicles);

internal sealed class DamageReport(IReportExporter exporter, ReportContext context) : ReportGenerator<DamageData>(exporter, context)
{
    public override ReportKind Kind => ReportKind.Damages;

    public override string Title => "Daune";

    protected override async Task<DamageData> CollectDataAsync(ReportParameters p, ReportPeriod period, CancellationToken ct)
    {
        var store = Context.Store;
        var vehicleFilter = await store.VehicleFilterAsync(p.Scope, ct);
        var damages = await store.ToListAsync(store.Damages.Where(d =>
            (p.PartnerId == null || d.PartnerId == p.PartnerId) && d.OpenedAt >= period.FromUtc && d.OpenedAt < period.ToUtc), ct);
        if (vehicleFilter is not null) damages = damages.Where(d => vehicleFilter.Contains(d.VehicleId)).ToList();

        var customers = new Dictionary<Guid, string>();
        foreach (var customerId in damages.Where(d => d.CustomerId != null).Select(d => d.CustomerId!.Value).Distinct())
        {
            customers[customerId] = await Context.Labels.CustomerAsync(customerId, ct);
        }

        var vehicleIds = damages.Select(d => d.VehicleId).Distinct().ToList();
        var vehicles = vehicleIds.Count == 0 ? [] : (await store.ToListAsync(store.Vehicles.Where(v => vehicleIds.Contains(v.Id)), ct)).ToDictionary(v => v.Id);
        return new DamageData(damages, customers, vehicles);
    }

    protected override ReportBody Aggregate(DamageData data, ReportParameters p, ReportPeriod period)
    {
        ReportColumn[] figures =
        [
            new("damages", "Daune", ColumnType.Integer), new("open", "Nedecise", ColumnType.Integer), new("cost", "Cost", ColumnType.Money),
            new("recovered", "Recuperat", ColumnType.Money), new("recoveryRate", "Recuperat %", ColumnType.Percent)
        ];

        object?[] Cells(IReadOnlyCollection<DamageFact> d) =>
            [d.Count, d.Count(x => DamageStatusNames.NotClosed.Contains(x.Status)), R(d.Sum(x => x.Cost)), R(d.Sum(x => x.Recovered)), ReportMoney.Percent(d.Sum(x => x.Recovered), d.Sum(x => x.Cost))];

        var byCustomer = data.Damages.GroupBy(d => d.CustomerId)
            .Select(g => (Name: g.Key is { } id ? data.Customers.GetValueOrDefault(id, id.ToString()) : "(fără client — constatată în flotă)", Items: g.ToList()))
            .OrderByDescending(g => g.Items.Sum(x => x.Cost)).ThenBy(g => g.Name)
            .Select(g => (IReadOnlyList<object?>)[g.Name, .. Cells(g.Items)])
            .ToList();
        var byVehicle = data.Damages.GroupBy(d => d.VehicleId)
            .Select(g => (Name: data.Vehicles.TryGetValue(g.Key, out var v) ? v.Label : g.Key.ToString(), Items: g.ToList()))
            .OrderByDescending(g => g.Items.Sum(x => x.Cost)).ThenBy(g => g.Name)
            .Select(g => (IReadOnlyList<object?>)[g.Name, .. Cells(g.Items)])
            .ToList();
        var list = data.Damages.OrderBy(d => d.OpenedAt)
            .Select(d => (IReadOnlyList<object?>)[
                Context.Clock.ToLocal(d.OpenedAt).ToString("yyyy-MM-dd HH:mm"),
                data.Vehicles.TryGetValue(d.VehicleId, out var v) ? v.Label : d.VehicleId.ToString(),
                d.CustomerId is { } c ? data.Customers.GetValueOrDefault(c, c.ToString()) : "-",
                d.Description, d.Severity, d.Status, d.IsLate ? "da" : "nu", R(d.Cost), R(d.Recovered)])
            .ToList();

        var cost = data.Damages.Sum(d => d.Cost);
        var recovered = data.Damages.Sum(d => d.Recovered);
        return new ReportBody(
            [
                Count("damages", "Daune", data.Damages.Count),
                Money("cost", "Cost total", cost),
                Money("recovered", "Recuperat de la clienți", recovered),
                Percent("recoveryRate", "Recuperat %", ReportMoney.Percent(recovered, cost)),
                Count("openCases", "Cazuri nedecise / neîncheiate", data.Damages.Count(d => DamageStatusNames.NotClosed.Contains(d.Status)))
            ],
            [
                new ReportSection("byCustomer", "Daune pe client", [new("customer", "Client"), .. figures], byCustomer, ["Total", .. Cells(data.Damages)]),
                new ReportSection("byVehicle", "Daune pe vehicul", [new("vehicle", "Vehicul"), .. figures], byVehicle, ["Total", .. Cells(data.Damages)]),
                new ReportSection("cases", "Cazurile de daună",
                [
                    new("openedAt", "Deschis"), new("vehicle", "Vehicul"), new("customer", "Client"), new("description", "Descriere"),
                    new("severity", "Gravitate", ColumnType.Integer), new("status", "Stare"), new("late", "După închidere"),
                    new("cost", "Cost", ColumnType.Money), new("recovered", "Recuperat", ColumnType.Money)
                ], list)
            ],
            ["Cost = suma aprobată de operator, altfel estimarea mecanicului, altfel costul sugerat. Recuperat = suma încasată de la client (0 cu asigurare completă sau anulat)."]);
    }
}

// =====================================================================================================================
// Top extras (count and revenue)
// =====================================================================================================================

internal sealed record ExtrasData(IReadOnlyList<BookingFact> Bookings);

internal sealed class ExtrasReport(IReportExporter exporter, ReportContext context) : ReportGenerator<ExtrasData>(exporter, context)
{
    public override ReportKind Kind => ReportKind.Extras;

    public override string Title => "Top extra-uri";

    protected override async Task<ExtrasData> CollectDataAsync(ReportParameters p, ReportPeriod period, CancellationToken ct) =>
        new(await Context.Store.ToListAsync(Context.Store.Bookings.In(p.Scope).ClosedBetween(period.FromUtc, period.ToUtc)
            .Where(b => b.Status == BookingStatusNames.Completed), ct));

    protected override ReportBody Aggregate(ExtrasData data, ReportParameters p, ReportPeriod period)
    {
        var extras = data.Bookings.SelectMany(b => b.Extras.Select(x => (Booking: b, Extra: x))).ToList();
        var extrasRevenue = extras.Sum(x => x.Extra.Amount);
        var rentalRevenue = data.Bookings.Sum(b => b.TotalPrice);
        var withExtras = data.Bookings.Count(b => b.Extras.Count > 0);

        var rows = extras.GroupBy(x => x.Extra.Type)
            .Select(g => (Type: g.Key, Bookings: g.Select(x => x.Booking.Id).Distinct().Count(), Quantity: g.Sum(x => x.Extra.Quantity), Revenue: g.Sum(x => x.Extra.Amount)))
            .OrderByDescending(x => x.Revenue).ThenByDescending(x => x.Bookings).ThenBy(x => x.Type)
            .Take(p.Top)
            .Select((x, i) => (IReadOnlyList<object?>)[
                i + 1, ReportNames.Extra(x.Type), x.Type, x.Bookings, x.Quantity, R(x.Revenue),
                ReportMoney.Percent(x.Revenue, extrasRevenue), x.Bookings == 0 ? 0m : R(x.Revenue / x.Bookings),
                ReportMoney.Percent(x.Bookings, data.Bookings.Count)])
            .ToList();

        return new ReportBody(
            [
                Money("extrasRevenue", "Venit din extra-uri", extrasRevenue),
                Percent("extrasShare", "Extra-uri din prețul închirierilor", ReportMoney.Percent(extrasRevenue, rentalRevenue)),
                Count("bookings", "Închirieri încheiate", data.Bookings.Count),
                Percent("bookingsWithExtras", "Închirieri cu extra-uri", ReportMoney.Percent(withExtras, data.Bookings.Count))
            ],
            [
                new ReportSection("topExtras", "Top extra-uri",
                [
                    new("rank", "#", ColumnType.Integer), new("extra", "Extra"), new("type", "Cod"), new("bookings", "Închirieri", ColumnType.Integer),
                    new("quantity", "Cantitate", ColumnType.Integer), new("revenue", "Venit", ColumnType.Money), new("revenueShare", "% din extra-uri", ColumnType.Percent),
                    new("averagePerBooking", "Mediu / închiriere", ColumnType.Money), new("takeRate", "% din închirieri", ColumnType.Percent)
                ], rows)
            ],
            ["Închirierile încheiate în perioadă; venitul fiecărui extra din liniile de preț (cu codul extra-ului)."]);
    }
}

// =====================================================================================================================
// Cancellation and no-show rates
// =====================================================================================================================

internal sealed record CancellationData(IReadOnlyList<BookingFact> Bookings, IReadOnlyDictionary<string, string> Names);

internal sealed class CancellationNoShowReport(IReportExporter exporter, ReportContext context) : ReportGenerator<CancellationData>(exporter, context)
{
    private static readonly ReportColumn[] RateColumns =
    [
        new("bookings", "Rezervări", ColumnType.Integer), new("completed", "Încheiate", ColumnType.Integer),
        new("cancelled", "Anulate", ColumnType.Integer), new("cancellationRate", "Anulare %", ColumnType.Percent),
        new("noShows", "Neprezentări", ColumnType.Integer), new("noShowRate", "Neprezentare %", ColumnType.Percent),
        new("rejected", "Respinse", ColumnType.Integer), new("rejectionRate", "Respingere %", ColumnType.Percent),
        new("penalties", "Penalizări reținute", ColumnType.Money)
    ];

    public override ReportKind Kind => ReportKind.Cancellations;

    public override string Title => "Rata de anulare și de neprezentare";

    protected override async Task<CancellationData> CollectDataAsync(ReportParameters p, ReportPeriod period, CancellationToken ct)
    {
        var bookings = await Context.Store.ToListAsync(Context.Store.Bookings.In(p.Scope).PickingUpBetween(period.FromUtc, period.ToUtc), ct);
        var names = new Dictionary<string, string>();
        foreach (var partnerId in bookings.Select(b => b.PartnerId).Distinct()) names["p:" + partnerId] = await Context.Labels.PartnerAsync(partnerId, ct);
        foreach (var locationId in bookings.Select(b => b.PickupLocationId).Distinct()) names["l:" + locationId] = await Context.Labels.LocationAsync(locationId, ct);
        return new CancellationData(bookings, names);
    }

    protected override ReportBody Aggregate(CancellationData data, ReportParameters p, ReportPeriod period)
    {
        var overall = BookingRates.For(data.Bookings);
        var penalties = data.Bookings.Sum(b => b.PenaltyAmount);

        IReadOnlyList<object?> Row(string name, IEnumerable<BookingFact> bookings)
        {
            var list = bookings.ToList();
            var r = BookingRates.For(list);
            return [name, r.Bookings, r.Completed, r.Cancelled, r.CancellationRate, r.NoShows, r.NoShowRate, r.Rejected, r.RejectionRate, R(list.Sum(b => b.PenaltyAmount))];
        }

        List<IReadOnlyList<object?>> Rows<TKey>(Func<BookingFact, TKey> key, Func<TKey, string> name) =>
            data.Bookings.GroupBy(key).Select(g => Row(name(g.Key), g)).Where(r => (int)r[1]! > 0).OrderByDescending(r => (int)r[1]!).ToList();

        var buckets = period.Buckets(p.Granularity);
        var byPeriod = buckets.Select(b => Row(b.Label, data.Bookings.Where(x => x.PickupAt >= b.FromUtc && x.PickupAt < b.ToUtc))).ToList();

        return new ReportBody(
            [
                Count("bookings", "Rezervări (plătite)", overall.Bookings),
                Percent("cancellationRate", "Rata de anulare", overall.CancellationRate),
                Percent("noShowRate", "Rata de neprezentare", overall.NoShowRate),
                Percent("rejectionRate", "Rata de respingere", overall.RejectionRate),
                Count("cancelled", "Anulate", overall.Cancelled),
                Count("noShows", "Neprezentări", overall.NoShows),
                Money("penalties", "Penalizări reținute", penalties)
            ],
            [
                new ReportSection("byPartner", "Pe firmă", [new("partner", "Firma"), .. RateColumns], Rows(b => b.PartnerId, id => data.Names.GetValueOrDefault("p:" + id, id.ToString())),
                    Row("Total", data.Bookings)),
                new ReportSection("byLocation", "Pe locația de ridicare", [new("location", "Locația"), .. RateColumns], Rows(b => b.PickupLocationId, id => data.Names.GetValueOrDefault("l:" + id, "-"))),
                new ReportSection("byClass", "Pe clasă", [new("class", "Clasa"), .. RateColumns], Rows(b => b.VehicleClass, c => c?.ToString() ?? "-")),
                new ReportSection("byPeriod", $"Pe {ReportNames.Granularity(p.Granularity)} (data ridicării)", [new("period", "Perioada"), .. RateColumns], byPeriod)
            ],
            ["Rezervările cu ridicarea în perioadă care au ajuns să fie plătite (fără ciorne, blocări și blocări expirate). Rata = număr / rezervări."]);
    }
}

// =====================================================================================================================
// Weekly summary (scheduled, e-mailed as PDF)
// =====================================================================================================================

internal sealed record WeeklySummaryData(
    IReadOnlyList<RevenueEntry> Revenue,
    decimal Cash,
    IReadOnlyList<VehicleFact> Fleet,
    IReadOnlyList<BookingFact> Occupying,
    IReadOnlyList<BookingFact> PickingUp,
    IReadOnlyList<DamageFact> Damages,
    IReadOnlyList<WorkOrderFact> WorkOrders,
    IReadOnlyDictionary<Guid, VehicleFact> Vehicles);

internal sealed class WeeklySummaryReport(IReportExporter exporter, ReportContext context) : ReportGenerator<WeeklySummaryData>(exporter, context)
{
    public override ReportKind Kind => ReportKind.WeeklySummary;

    public override string Title => "Raport săptămânal";

    protected override async Task<WeeklySummaryData> CollectDataAsync(ReportParameters p, ReportPeriod period, CancellationToken ct)
    {
        var store = Context.Store;
        var scope = p.Scope;
        var (revenue, vehicles) = await CollectRevenueAsync(store, scope, period.FromUtc, period.ToUtc, ct);
        var cash = await CollectCashAsync(store, scope, period.FromUtc, period.ToUtc, ct);
        var fleet = await FleetAsync(store, scope, period.FromUtc, period.ToUtc, ct);
        var ids = fleet.Select(v => v.Id).ToList();
        var occupying = ids.Count == 0 ? [] : await store.ToListAsync(store.Bookings.OccupyingBetween(ids, period.FromUtc, period.ToUtc), ct);
        var pickingUp = await store.ToListAsync(store.Bookings.In(scope).PickingUpBetween(period.FromUtc, period.ToUtc), ct);
        var damages = await store.ToListAsync(store.Damages.Where(d => (scope.PartnerId == null || d.PartnerId == scope.PartnerId) && d.OpenedAt >= period.FromUtc && d.OpenedAt < period.ToUtc), ct);
        var workOrders = await store.ToListAsync(store.WorkOrders.Where(o => (scope.PartnerId == null || o.PartnerId == scope.PartnerId) && o.ClosedAt >= period.FromUtc && o.ClosedAt < period.ToUtc), ct);
        var allVehicles = new Dictionary<Guid, VehicleFact>(vehicles);
        foreach (var v in fleet) allVehicles[v.Id] = v;
        return new WeeklySummaryData(revenue, cash, fleet, occupying, pickingUp, damages, workOrders, allVehicles);
    }

    protected override ReportBody Aggregate(WeeklySummaryData data, ReportParameters p, ReportPeriod period)
    {
        var revenue = RevenueBreakdown.Sum(data.Revenue.Select(e => e.Amounts));
        var occupancy = OccupancyCalculator.ForFleet(data.Fleet, data.Occupying, period.FromUtc, period.ToUtc);
        var rates = BookingRates.For(data.PickingUp);

        var byClass = data.Revenue.GroupBy(e => e.Class?.ToString() ?? "-").OrderBy(g => g.Key)
            .Select(g => (IReadOnlyList<object?>)[g.Key, .. RevenueCells(g.Select(e => e.BookingId).Where(id => id != null).Distinct().Count(), RevenueBreakdown.Sum(g.Select(e => e.Amounts)))])
            .ToList();
        var topVehicles = data.Revenue.GroupBy(e => e.VehicleId)
            .Select(g => (Name: data.Vehicles.TryGetValue(g.Key, out var v) ? v.Label : g.Key.ToString(), Net: RevenueBreakdown.Sum(g.Select(e => e.Amounts)).Net,
                Occupancy: data.Vehicles.TryGetValue(g.Key, out var vehicle) ? OccupancyCalculator.ForVehicle(vehicle, data.Occupying, period.FromUtc, period.ToUtc).Percent : 0m))
            .OrderByDescending(x => x.Net).Take(5)
            .Select(x => (IReadOnlyList<object?>)[x.Name, R(x.Net), x.Occupancy])
            .ToList();

        return new ReportBody(
            [
                Money("netRevenue", "Venit net", revenue.Net),
                Money("grossRevenue", "Venit brut", revenue.Gross),
                Money("refunds", "Rambursări", revenue.Refunds),
                Money("cashCollected", "Încasat", data.Cash),
                Percent("occupancy", "Ocuparea flotei", occupancy.Percent),
                Count("bookings", "Rezervări cu ridicare în săptămână", rates.Bookings),
                Percent("cancellationRate", "Rata de anulare", rates.CancellationRate),
                Percent("noShowRate", "Rata de neprezentare", rates.NoShowRate),
                Count("damages", "Daune noi", data.Damages.Count),
                Money("damageCost", "Costul daunelor", data.Damages.Sum(d => d.Cost)),
                Money("maintenanceCost", "Cost întreținere", data.WorkOrders.Sum(o => o.TotalCost))
            ],
            [
                new ReportSection("revenueByClass", "Venit pe clasă", [new("class", "Clasa"), .. RevenueColumns], byClass, ["Total", .. RevenueCells(data.Revenue.Select(e => e.BookingId).Where(id => id != null).Distinct().Count(), revenue)]),
                new ReportSection("topVehicles", "Top 5 vehicule după venit", [new("vehicle", "Vehicul"), new("net", "Venit net", ColumnType.Money), new("occupancy", "Ocupare %", ColumnType.Percent)], topVehicles)
            ]);
    }
}
