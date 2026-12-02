using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Reporting.Application.Projections;
using RentCar.Modules.Reporting.Application.Reports;
using RentCar.Modules.Reporting.Domain.Calculations;
using RentCar.Modules.Reporting.Domain.ReadModel;
using RentCar.Shared.Time;

namespace RentCar.Modules.Reporting.Application.Dashboard;

/// <param name="PartnerId">Null: every company (Admin).</param>
/// <param name="RevenueChangePercent">This month (to date) vs. the whole of last month; null when last month had no revenue.</param>
public sealed record DashboardKpis(
    Guid? PartnerId,
    string Currency,
    decimal RevenueThisMonth,
    decimal RevenueLastMonth,
    decimal? RevenueChangePercent,
    decimal OccupancyTodayPercent,
    int VehiclesTotal,
    int ActiveRentals,
    int ConfirmedUpcoming,
    int PendingConfirmation,
    int VehiclesInService,
    int VehiclesDamaged,
    int DocumentsExpiringSoon,
    int DocumentsExpired,
    int OpenDamageCases,
    DateTime GeneratedAtUtc);

public enum SeriesMetric
{
    /// <summary>Net revenue recognised in the period.</summary>
    Revenue,

    /// <summary>Fleet occupancy (%).</summary>
    Occupancy,

    /// <summary>Bookings created (paid ones, by creation date).</summary>
    Bookings,

    /// <summary>Cancellation rate (%) of the bookings picking up in the period.</summary>
    Cancellations
}

public sealed record SeriesQuery(Guid? PartnerId, SeriesMetric Metric = SeriesMetric.Revenue, Granularity Granularity = Granularity.Day, DateOnly? From = null, DateOnly? To = null);

public sealed record SeriesPoint(string Label, DateOnly From, DateOnly To, decimal Value);

public sealed record DashboardSeries(Guid? PartnerId, SeriesMetric Metric, Granularity Granularity, DateOnly From, DateOnly To, IReadOnlyList<SeriesPoint> Points, DateTime GeneratedAtUtc);

/// <summary>Dashboard figures for a company or for the whole platform. The scope is decided by the tenant proxy above.</summary>
internal interface IDashboardService
{
    Task<DashboardKpis> GetKpisAsync(Guid? partnerId, CancellationToken cancellationToken = default);

    Task<DashboardSeries> GetSeriesAsync(SeriesQuery query, CancellationToken cancellationToken = default);
}

/// <summary>The real subject: computes the figures from the read model on every call.</summary>
internal sealed class DashboardService(IReportingStore store, IClock clock, IOptions<ReportingOptions> options) : IDashboardService
{
    public async Task<DashboardKpis> GetKpisAsync(Guid? partnerId, CancellationToken ct = default)
    {
        var scope = new ReportScope(partnerId);
        var today = clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var thisMonth = new ReportPeriod(monthStart, today, clock.TimeZone);
        var lastMonth = new ReportPeriod(monthStart.AddMonths(-1), monthStart.AddDays(-1), clock.TimeZone);

        var (current, _) = await ReportFigures.CollectRevenueAsync(store, scope, thisMonth.FromUtc, thisMonth.ToUtc, ct);
        var (previous, _) = await ReportFigures.CollectRevenueAsync(store, scope, lastMonth.FromUtc, lastMonth.ToUtc, ct);
        var revenueNow = RevenueBreakdown.Sum(current.Select(e => e.Amounts)).Net;
        var revenueBefore = RevenueBreakdown.Sum(previous.Select(e => e.Amounts)).Net;

        var day = new ReportPeriod(today, today, clock.TimeZone);
        var fleet = await ReportFigures.FleetAsync(store, scope, day.FromUtc, day.ToUtc, ct);
        var ids = fleet.Select(v => v.Id).ToList();
        var occupying = ids.Count == 0 ? [] : await store.ToListAsync(store.Bookings.OccupyingBetween(ids, day.FromUtc, day.ToUtc), ct);
        var occupancy = OccupancyCalculator.ForFleet(fleet, occupying, day.FromUtc, day.ToUtc);

        var openBookings = await store.ToListAsync(store.Bookings.In(scope)
            .Where(b => b.Status == BookingStatusNames.Active || b.Status == BookingStatusNames.Confirmed || b.Status == BookingStatusNames.PendingConfirmation)
            .Select(b => b.Status), ct);

        var inUse = fleet.Where(v => v.Status != VehicleStatusNames.Decommissioned).ToList();
        var inUseIds = inUse.Select(v => v.Id).ToHashSet();
        var warnUntil = today.AddDays(options.Value.DocumentExpiryWarningDays);
        var documents = await store.ToListAsync(store.Documents.Where(d => (partnerId == null || d.PartnerId == partnerId) && d.ExpiresOn <= warnUntil), ct);
        documents = documents.Where(d => inUseIds.Contains(d.VehicleId)).ToList();

        var openDamages = await store.ToListAsync(store.Damages.Where(d =>
            (partnerId == null || d.PartnerId == partnerId) &&
            (d.Status == DamageStatusNames.Open || d.Status == DamageStatusNames.Estimated || d.Status == DamageStatusNames.Approved)).Select(d => d.Id), ct);

        return new DashboardKpis(
            partnerId, options.Value.Currency,
            ReportMoney.Round(revenueNow), ReportMoney.Round(revenueBefore),
            revenueBefore == 0 ? null : ReportMoney.Percent(revenueNow - revenueBefore, revenueBefore),
            occupancy.Percent,
            inUse.Count,
            openBookings.Count(s => s == BookingStatusNames.Active),
            openBookings.Count(s => s == BookingStatusNames.Confirmed),
            openBookings.Count(s => s == BookingStatusNames.PendingConfirmation),
            inUse.Count(v => v.Status == VehicleStatusNames.InService),
            inUse.Count(v => v.Status == VehicleStatusNames.Damaged),
            documents.Count(d => d.ExpiresOn >= today),
            documents.Count(d => d.ExpiresOn < today),
            openDamages.Count,
            clock.UtcNow);
    }

    public async Task<DashboardSeries> GetSeriesAsync(SeriesQuery query, CancellationToken ct = default)
    {
        var to = query.To ?? clock.Today;
        var from = query.From ?? to.AddDays(-(options.Value.DefaultPeriodDays - 1));
        var period = new ReportPeriod(from, to, clock.TimeZone);
        var buckets = period.Buckets(query.Granularity);
        var scope = new ReportScope(query.PartnerId);

        IReadOnlyList<decimal> values;
        switch (query.Metric)
        {
            case SeriesMetric.Revenue:
            {
                var (entries, _) = await ReportFigures.CollectRevenueAsync(store, scope, period.FromUtc, period.ToUtc, ct);
                values = buckets.Select(b => ReportMoney.Round(RevenueBreakdown.Sum(entries.Where(e => e.At >= b.FromUtc && e.At < b.ToUtc).Select(e => e.Amounts)).Net)).ToList();
                break;
            }
            case SeriesMetric.Occupancy:
            {
                var fleet = await ReportFigures.FleetAsync(store, scope, period.FromUtc, period.ToUtc, ct);
                var ids = fleet.Select(v => v.Id).ToList();
                var bookings = ids.Count == 0 ? [] : await store.ToListAsync(store.Bookings.OccupyingBetween(ids, period.FromUtc, period.ToUtc), ct);
                values = buckets.Select(b => OccupancyCalculator.ForFleet(fleet, bookings, b.FromUtc, b.ToUtc).Percent).ToList();
                break;
            }
            case SeriesMetric.Bookings:
            {
                var created = await store.ToListAsync(store.Bookings.In(scope).Where(b => b.CreatedAt >= period.FromUtc && b.CreatedAt < period.ToUtc), ct);
                created = created.Where(b => !BookingStatusNames.Unpaid.Contains(b.Status)).ToList();
                values = buckets.Select(b => (decimal)created.Count(x => x.CreatedAt >= b.FromUtc && x.CreatedAt < b.ToUtc)).ToList();
                break;
            }
            default:
            {
                var picking = await store.ToListAsync(store.Bookings.In(scope).PickingUpBetween(period.FromUtc, period.ToUtc), ct);
                values = buckets.Select(b => BookingRates.For(picking.Where(x => x.PickupAt >= b.FromUtc && x.PickupAt < b.ToUtc)).CancellationRate).ToList();
                break;
            }
        }

        return new DashboardSeries(query.PartnerId, query.Metric, query.Granularity, from, to,
            buckets.Select((b, i) => new SeriesPoint(b.Label, b.From, b.To, values[i])).ToList(), clock.UtcNow);
    }
}

/// <summary>
/// PROXY with cache (spec §12, #9 — second use, after the multi-tenant protection proxies). Same interface as the
/// <see cref="DashboardService"/> it wraps; serves repeated requests from memory for <c>Reporting:DashboardCacheMinutes</c>.
/// The cache key holds the scope's version from <see cref="IReportCacheInvalidator"/>, which the projector bumps when a
/// relevant event changes the read model — so new data shows up immediately, not only after the expiry.
/// </summary>
internal sealed class CachingReportProxy(
    IDashboardService inner,
    IMemoryCache cache,
    IReportCacheInvalidator versions,
    IOptions<ReportingOptions> options,
    ILogger<CachingReportProxy> logger) : IDashboardService
{
    public Task<DashboardKpis> GetKpisAsync(Guid? partnerId, CancellationToken ct = default) =>
        GetOrComputeAsync($"kpis|{partnerId?.ToString() ?? "all"}|{versions.VersionOf(partnerId)}", () => inner.GetKpisAsync(partnerId, ct));

    public Task<DashboardSeries> GetSeriesAsync(SeriesQuery query, CancellationToken ct = default) =>
        GetOrComputeAsync($"series|{query.PartnerId?.ToString() ?? "all"}|{query.Metric}|{query.Granularity}|{query.From}|{query.To}|{versions.VersionOf(query.PartnerId)}",
            () => inner.GetSeriesAsync(query, ct));

    private async Task<T> GetOrComputeAsync<T>(string key, Func<Task<T>> compute) where T : class
    {
        key = "reporting:dashboard:" + key;
        if (cache.TryGetValue(key, out T? cached) && cached is not null)
        {
            logger.LogDebug("Dashboard cache hit {Key}", key);
            return cached;
        }

        var value = await compute();
        cache.Set(key, value, TimeSpan.FromMinutes(Math.Max(0.1, options.Value.DashboardCacheMinutes)));
        return value;
    }
}
