using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentCar.Modules.Reporting.Application;
using RentCar.Modules.Reporting.Application.Dashboard;
using RentCar.Modules.Reporting.Application.Projections;
using RentCar.Modules.Reporting.Application.Reports;
using RentCar.Modules.Reporting.Domain.Calculations;
using RentCar.Modules.Reporting.Domain.Documents;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Reporting.Api;

/// <summary>
/// Reports (Bridge: any report × any format; Template Method: validate → collect → aggregate → model → export),
/// the dashboard (behind the caching proxy) and the read-model administration. Admin: every company (or ?partnerId=);
/// Operator: only his company (multi-tenant proxy).
/// </summary>
[ApiController]
[Route("api/reporting")]
[Authorize(Roles = Roles.AdminOrOperator)]
public sealed class ReportingController(IReportingApi reporting) : ControllerBase
{
    private static readonly IReadOnlyDictionary<string, ReportKind> Kinds = new Dictionary<string, ReportKind>(StringComparer.OrdinalIgnoreCase)
    {
        ["occupancy"] = ReportKind.Occupancy,
        ["revenue"] = ReportKind.Revenue,
        ["maintenance-costs"] = ReportKind.MaintenanceCosts,
        ["damages"] = ReportKind.Damages,
        ["extras"] = ReportKind.Extras,
        ["cancellations"] = ReportKind.Cancellations,
        ["weekly-summary"] = ReportKind.WeeklySummary
    };

    private static readonly IReadOnlyDictionary<string, ReportFormat> Formats = new Dictionary<string, ReportFormat>(StringComparer.OrdinalIgnoreCase)
    {
        ["json"] = ReportFormat.Json,
        ["pdf"] = ReportFormat.Pdf,
        ["xlsx"] = ReportFormat.Xlsx,
        ["excel"] = ReportFormat.Xlsx,
        ["csv"] = ReportFormat.Csv
    };

    /// <summary>The available reports and formats.</summary>
    [HttpGet("reports")]
    public IActionResult Catalog() => Ok(new
    {
        reports = Kinds.Keys,
        formats = new[] { "json", "pdf", "xlsx", "csv" },
        granularities = Enum.GetNames<Granularity>(),
        groupBy = Enum.GetNames<RevenueGrouping>()
    });

    /// <summary>
    /// A report: occupancy, revenue, maintenance-costs, damages, extras, cancellations, weekly-summary.
    /// Filters: period (local days, default the last 30), company, location, class, vehicle; granularity day / week / month;
    /// revenue grouped by vehicle / class / location / partner; ?format=json (default) | pdf | xlsx | csv.
    /// </summary>
    [HttpGet("reports/{kind}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Report(
        string kind,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid? partnerId,
        [FromQuery] Guid? locationId,
        [FromQuery] VehicleClass? vehicleClass,
        [FromQuery] Guid? vehicleId,
        [FromQuery] Granularity granularity = Granularity.Day,
        [FromQuery] RevenueGrouping groupBy = RevenueGrouping.Vehicle,
        [FromQuery] int top = 20,
        [FromQuery] string format = "json",
        CancellationToken ct = default)
    {
        if (!Kinds.TryGetValue(kind, out var reportKind))
        {
            return Error.NotFound("Reporting.UnknownReport", $"Unknown report '{kind}'. Available: {string.Join(", ", Kinds.Keys)}.").ToProblem();
        }

        if (!Formats.TryGetValue(format, out var reportFormat))
        {
            return Error.Validation("Reporting.UnknownFormat", "Use format=json, pdf, xlsx or csv.").ToProblem();
        }

        var result = await reporting.GenerateReportAsync(reportKind, reportFormat,
            new ReportParameters(from, to, partnerId, locationId, vehicleClass, vehicleId, granularity, groupBy, top), ct);
        if (result.IsFailure) return result.Error.ToProblem();

        return reportFormat == ReportFormat.Json
            ? File(result.Value.Content, result.Value.ContentType)
            : File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
    }

    /// <summary>KPIs: revenue this month vs. last month, occupancy today, active bookings, vehicles in service, expiring documents, open damage cases.</summary>
    [HttpGet("dashboard")]
    [ProducesResponseType<DashboardKpis>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Dashboard([FromQuery] Guid? partnerId, CancellationToken ct) => Respond(await reporting.GetDashboardAsync(partnerId, ct));

    /// <summary>A time series for charts: revenue, occupancy, bookings or cancellations per day / week / month.</summary>
    [HttpGet("dashboard/series")]
    [ProducesResponseType<DashboardSeries>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Series(
        [FromQuery] SeriesMetric metric = SeriesMetric.Revenue,
        [FromQuery] Granularity granularity = Granularity.Day,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid? partnerId = null,
        CancellationToken ct = default)
    {
        if (from is not null && to is not null && (from > to || to.Value.DayNumber - from.Value.DayNumber > 1100))
        {
            return Error.Validation("Reporting.InvalidPeriod", "'from' must not be after 'to' and the period may span at most 1100 days.").ToProblem();
        }

        return Respond(await reporting.GetSeriesAsync(new SeriesQuery(partnerId, metric, granularity, from, to), ct));
    }

    /// <summary>Rebuilds the read model from the other modules' current data (Admin).</summary>
    /// <summary>Status history of a vehicle (from the Fleet events). Operators: vehicles of their company.</summary>
    [HttpGet("vehicles/{vehicleId:guid}/status-history")]
    [ProducesResponseType<IReadOnlyList<VehicleStatusChangeDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> StatusHistory(Guid vehicleId, [FromQuery] Guid? partnerId, CancellationToken ct) => Respond(await reporting.GetVehicleStatusHistoryAsync(vehicleId, partnerId, 200, ct));

    [HttpPost("projections/rebuild")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<RebuildResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Rebuild(CancellationToken ct) => Respond(await reporting.RebuildProjectionsAsync(ct));

    /// <summary>Sends the weekly report now (Admin) — for the week starting on <paramref name="weekStart"/> (a Monday; default last week), optionally to one company only. Does not replace the scheduled Monday send.</summary>
    [HttpPost("scheduled/weekly/run")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<WeeklyRunResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RunWeekly([FromQuery] DateOnly? weekStart, [FromQuery] Guid? partnerId, CancellationToken ct) => Respond(await reporting.RunWeeklyReportAsync(weekStart, partnerId, ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}
