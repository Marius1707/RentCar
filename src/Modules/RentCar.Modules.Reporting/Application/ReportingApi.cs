using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Reporting.Application.Dashboard;
using RentCar.Modules.Reporting.Application.Projections;
using RentCar.Modules.Reporting.Application.Reports;
using RentCar.Modules.Reporting.Domain.Documents;
using RentCar.Modules.Reporting.Domain.ReadModel;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Reporting.Application;

public sealed record WeeklyRunResult(string Key, DateOnly WeekStart, DateOnly WeekEnd, int Reports, int Recipients, bool AlreadySent);

/// <summary>What the controllers use. Registered as <see cref="TenantReportingApiProxy"/> → <see cref="ReportingApi"/>.</summary>
public interface IReportingApi
{
    Task<Result<ReportFile>> GenerateReportAsync(ReportKind kind, ReportFormat format, ReportParameters parameters, CancellationToken ct = default);

    Task<Result<DashboardKpis>> GetDashboardAsync(Guid? partnerId, CancellationToken ct = default);

    Task<Result<DashboardSeries>> GetSeriesAsync(SeriesQuery query, CancellationToken ct = default);

    Task<Result<RebuildResult>> RebuildProjectionsAsync(CancellationToken ct = default);

    Task<Result<WeeklyRunResult>> RunWeeklyReportAsync(DateOnly? weekStart, Guid? partnerId = null, CancellationToken ct = default);

    /// <summary>The status changes of a vehicle known from the Fleet events (Fleet itself keeps only the current status), newest first.</summary>
    Task<Result<IReadOnlyList<VehicleStatusChangeDto>>> GetVehicleStatusHistoryAsync(Guid vehicleId, Guid? partnerId, int take = 200, CancellationToken ct = default);
}

internal sealed class ReportingApi(
    IReportFactory reports,
    IDashboardService dashboard,
    ProjectionRebuilder rebuilder,
    WeeklyReportService weekly,
    IReportingStore store) : IReportingApi
{
    public async Task<Result<IReadOnlyList<VehicleStatusChangeDto>>> GetVehicleStatusHistoryAsync(Guid vehicleId, Guid? partnerId, int take = 200, CancellationToken ct = default)
    {
        var query = store.StatusChanges.Where(c => c.VehicleId == vehicleId && (partnerId == null || c.PartnerId == partnerId))
            .OrderByDescending(c => c.OccurredAt)
            .Take(Math.Clamp(take, 1, 1000))
            .Select(c => new VehicleStatusChangeDto(c.FromStatus, c.ToStatus, c.OccurredAt));
        return await store.ToListAsync(query, ct);
    }

    public async Task<Result<ReportFile>> GenerateReportAsync(ReportKind kind, ReportFormat format, ReportParameters parameters, CancellationToken ct = default) =>
        await reports.Create(kind, format).GenerateAsync(parameters, ct);

    public async Task<Result<DashboardKpis>> GetDashboardAsync(Guid? partnerId, CancellationToken ct = default) =>
        await dashboard.GetKpisAsync(partnerId, ct);

    public async Task<Result<DashboardSeries>> GetSeriesAsync(SeriesQuery query, CancellationToken ct = default) =>
        await dashboard.GetSeriesAsync(query, ct);

    public async Task<Result<RebuildResult>> RebuildProjectionsAsync(CancellationToken ct = default) =>
        await rebuilder.RebuildAsync(ct);

    public Task<Result<WeeklyRunResult>> RunWeeklyReportAsync(DateOnly? weekStart, Guid? partnerId = null, CancellationToken ct = default) =>
        weekly.RunAsync(weekStart, manual: true, partnerId, ct);
}

/// <summary>One status change of a vehicle (Available → Reserved → Rented …).</summary>
public sealed record VehicleStatusChangeDto(string FromStatus, string ToStatus, DateTime OccurredAt);

public static class ReportingErrors
{
    public static Error PartnerNotFound(Guid partnerId) => Error.NotFound("Reporting.PartnerNotFound", $"Company '{partnerId}' was not found.");

    public static readonly Error Forbidden = Error.Forbidden("Reporting.Forbidden", "Reports are available to administrators and operators.");

    public static readonly Error AdminOnly = Error.Forbidden("Reporting.AdminOnly", "Only an administrator can do this.");
}

/// <summary>
/// Multi-tenant PROTECTION PROXY (the platform's existing pattern): Admin sees every company (no partner = global);
/// an Operator only his company — the scope is forced to it, and asking for another company answers 404 (its existence is not
/// revealed). Rebuild and the manual weekly run are for Admin only.
/// </summary>
internal sealed class TenantReportingApiProxy(IReportingApi inner, ICurrentUser user) : IReportingApi
{
    public Task<Result<ReportFile>> GenerateReportAsync(ReportKind kind, ReportFormat format, ReportParameters parameters, CancellationToken ct = default) =>
        Scoped(parameters.PartnerId, partnerId => inner.GenerateReportAsync(kind, format, parameters with { PartnerId = partnerId }, ct));

    public Task<Result<DashboardKpis>> GetDashboardAsync(Guid? partnerId, CancellationToken ct = default) =>
        Scoped(partnerId, scoped => inner.GetDashboardAsync(scoped, ct));

    public Task<Result<DashboardSeries>> GetSeriesAsync(SeriesQuery query, CancellationToken ct = default) =>
        Scoped(query.PartnerId, scoped => inner.GetSeriesAsync(query with { PartnerId = scoped }, ct));

    public Task<Result<IReadOnlyList<VehicleStatusChangeDto>>> GetVehicleStatusHistoryAsync(Guid vehicleId, Guid? partnerId, int take = 200, CancellationToken ct = default) =>
        Scoped(partnerId, scoped => inner.GetVehicleStatusHistoryAsync(vehicleId, scoped, take, ct)); // an operator only sees rows of his company

    public Task<Result<RebuildResult>> RebuildProjectionsAsync(CancellationToken ct = default) =>
        user.IsAdmin() ? inner.RebuildProjectionsAsync(ct) : Task.FromResult(Result.Failure<RebuildResult>(ReportingErrors.AdminOnly));

    public Task<Result<WeeklyRunResult>> RunWeeklyReportAsync(DateOnly? weekStart, Guid? partnerId = null, CancellationToken ct = default) =>
        user.IsAdmin() ? inner.RunWeeklyReportAsync(weekStart, partnerId, ct) : Task.FromResult(Result.Failure<WeeklyRunResult>(ReportingErrors.AdminOnly));

    private Task<Result<T>> Scoped<T>(Guid? requested, Func<Guid?, Task<Result<T>>> next)
    {
        if (user.IsAdmin()) return next(requested);
        if (!user.IsInRole(UserRole.Operator) || user.PartnerId is not { } own) return Task.FromResult(Result.Failure<T>(ReportingErrors.Forbidden));
        if (requested is { } partnerId && partnerId != own) return Task.FromResult(Result.Failure<T>(ReportingErrors.PartnerNotFound(partnerId)));
        return next(own);
    }
}

/// <summary>
/// Weekly report (spec §10): on <c>Reporting:Weekly:DayOfWeek</c> (Monday) from <c>Hour</c> (07:00, local time), the summary of
/// the previous week (Monday – Sunday) is e-mailed as PDF through Notifications: each company's report to its operators, the
/// global one to the admins. Sent once per week (a <see cref="ScheduledReportRun"/> row; each e-mail has an idempotency key).
/// </summary>
internal sealed class WeeklyReportService(
    IReportFactory reports,
    IReportingStore store,
    IUserContactDirectory contacts,
    IPartnerDirectory partners,
    INotificationSender sender,
    IClock clock,
    IOptions<ReportingOptions> options,
    ILogger<WeeklyReportService> logger)
{
    /// <summary>Called by the background job: sends last week's report when it is due and not sent yet.</summary>
    public async Task<WeeklyRunResult?> RunIfDueAsync(CancellationToken ct = default)
    {
        var o = options.Value.Weekly;
        if (!o.Enabled) return null;

        var local = clock.ToLocal(clock.UtcNow);
        var today = DateOnly.FromDateTime(local);
        var sendDay = today.AddDays(-(((int)today.DayOfWeek - (int)o.DayOfWeek + 7) % 7));
        if (sendDay == today && local.Hour < o.Hour) return null; // today is the day, but not yet the hour

        var weekStart = Monday(sendDay).AddDays(-7);
        var result = await RunAsync(weekStart, manual: false, partnerId: null, ct);
        return result.IsSuccess ? result.Value : null;
    }

    /// <param name="weekStart">Monday of the week to report (default: last week).</param>
    /// <param name="manual">An admin's run: sends even if the week was already sent and is not recorded as the scheduled send
    /// (the e-mails are still deduplicated per recipient by their idempotency key).</param>
    /// <param name="partnerId">Manual run for one company only (its operators; no global report to the admins).</param>
    public async Task<Result<WeeklyRunResult>> RunAsync(DateOnly? weekStart, bool manual, Guid? partnerId = null, CancellationToken ct = default)
    {
        var start = Monday(weekStart ?? Monday(clock.Today).AddDays(-7));
        var end = start.AddDays(6);
        var key = $"weekly:{start:yyyy-MM-dd}";

        var alreadySent = await store.FirstOrDefaultAsync(store.Runs.Where(r => r.Key == key), ct) is not null;
        if (alreadySent && !manual) return new WeeklyRunResult(key, start, end, 0, 0, AlreadySent: true);

        var partnerIds = partnerId is { } only
            ? new List<Guid> { only }
            : (await store.ToListAsync(store.Vehicles.Where(v => v.Status != VehicleStatusNames.Decommissioned).Select(v => v.PartnerId), ct)).Distinct().ToList();
        var sentReports = 0;
        var recipients = 0;

        foreach (var company in partnerIds)
        {
            var operators = (await contacts.ListStaffAsync(company, [Roles.Operator], ct)).Where(c => c.IsActive && c.PartnerId == company).ToList();
            if (operators.Count == 0) continue;

            var sent = await SendAsync(company, (await partners.GetPartnerAsync(company, ct))?.Name ?? company.ToString(), operators, start, end, ct);
            if (sent > 0) sentReports++;
            recipients += sent;
        }

        var admins = partnerId is null
            ? (await contacts.ListStaffAsync(null, [Roles.Admin], ct)).Where(c => c.IsActive && c.Role == Roles.Admin).ToList()
            : new List<UserContact>();
        if (admins.Count > 0)
        {
            var sent = await SendAsync(null, "toate firmele", admins, start, end, ct);
            if (sent > 0) sentReports++;
            recipients += sent;
        }

        if (!alreadySent && !manual)
        {
            store.Add(ScheduledReportRun.Create(key, clock.UtcNow, recipients));
            await store.SaveChangesAsync(ct);
        }

        logger.LogInformation("Weekly report {Key}: {Reports} report(s) to {Recipients} recipient(s).", key, sentReports, recipients);
        return new WeeklyRunResult(key, start, end, sentReports, recipients, alreadySent);
    }

    private async Task<int> SendAsync(Guid? partnerId, string scopeName, IReadOnlyList<UserContact> recipients, DateOnly start, DateOnly end, CancellationToken ct)
    {
        var parameters = new ReportParameters(start, end, partnerId);
        var pdf = await reports.Create(ReportKind.WeeklySummary, ReportFormat.Pdf).GenerateAsync(parameters, ct);
        var json = await reports.Create(ReportKind.WeeklySummary, ReportFormat.Json).GenerateAsync(parameters, ct);
        if (pdf.IsFailure || json.IsFailure)
        {
            logger.LogWarning("Weekly report for {Scope} could not be generated: {Error}", scopeName, pdf.IsFailure ? pdf.Error.Message : json.Error.Message);
            return 0;
        }

        var subject = $"RentCar – raport săptămânal {start:dd.MM} – {end:dd.MM.yyyy} ({scopeName})";
        var body = Body(scopeName, start, end, json.Value);
        var sent = 0;
        foreach (var recipient in recipients)
        {
            var result = await sender.SendAsync(new NotificationMessage(
                NotificationChannel.Email, recipient.Email, subject, body, recipient.UserId,
                [new NotificationAttachment(pdf.Value.FileName, pdf.Value.ContentType, pdf.Value.Content)],
                NotificationTopics.WeeklyReport,
                $"weekly-report:{start:yyyy-MM-dd}:{partnerId?.ToString() ?? "all"}:{recipient.UserId}"), ct);
            if (result.IsSuccess) sent++;
            else logger.LogWarning("Weekly report to {UserId} failed: {Error}", recipient.UserId, result.Error.Message);
        }

        return sent;
    }

    /// <summary>The plain-text body: the headline figures (the PDF has the rest).</summary>
    private static string Body(string scopeName, DateOnly start, DateOnly end, ReportFile json)
    {
        var text = new StringBuilder()
            .AppendLine($"Raportul săptămânal RentCar ({scopeName}), {start:dd.MM.yyyy} – {end:dd.MM.yyyy}.")
            .AppendLine();
        using var document = System.Text.Json.JsonDocument.Parse(json.Content);
        if (document.RootElement.TryGetProperty("kpiList", out var kpis))
        {
            foreach (var kpi in kpis.EnumerateArray())
            {
                var value = kpi.GetProperty("value").GetDecimal().ToString("#,##0.##", CultureInfo.InvariantCulture);
                var suffix = kpi.GetProperty("type").GetString() switch { "Percent" => " %", "Money" => " MDL", _ => "" };
                text.AppendLine($"- {kpi.GetProperty("label").GetString()}: {value}{suffix}");
            }
        }

        return text.AppendLine().AppendLine("Detaliile sunt în PDF-ul atașat.").ToString();
    }

    private static DateOnly Monday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
}
