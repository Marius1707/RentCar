using FluentValidation;
using Microsoft.Extensions.Options;
using RentCar.Modules.Reporting.Domain.Calculations;
using RentCar.Modules.Reporting.Domain.Documents;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Reporting.Application.Reports;

public enum RevenueGrouping
{
    Vehicle,
    Class,
    Location,
    Partner
}

/// <summary>Filters of a report. Period: local calendar days [From, To]; default = the last <c>Reporting:DefaultPeriodDays</c> days.</summary>
public sealed record ReportParameters(
    DateOnly? From = null,
    DateOnly? To = null,
    Guid? PartnerId = null,
    Guid? LocationId = null,
    VehicleClass? VehicleClass = null,
    Guid? VehicleId = null,
    Granularity Granularity = Granularity.Day,
    RevenueGrouping GroupBy = RevenueGrouping.Vehicle,
    int Top = 20)
{
    public ReportScope Scope => new(PartnerId, LocationId, VehicleClass, VehicleId);
}

internal sealed class ReportParametersValidator : AbstractValidator<ReportParameters>
{
    public ReportParametersValidator(IOptions<ReportingOptions> options)
    {
        var o = options.Value;
        RuleFor(p => p).Must(p => p.From is null || p.To is null || p.From <= p.To).OverridePropertyName("from").WithMessage("'from' must not be after 'to'.");
        RuleFor(p => p).Must(p => p.From is null || p.To is null || p.To.Value.DayNumber - p.From.Value.DayNumber < o.MaxPeriodDays)
            .OverridePropertyName("to").WithMessage($"The period may span at most {o.MaxPeriodDays} days.");
        RuleFor(p => p).Must(p => p.Granularity != Granularity.Day || p.From is null || p.To is null || p.To.Value.DayNumber - p.From.Value.DayNumber < o.MaxDailyBuckets)
            .OverridePropertyName("granularity").WithMessage($"Daily granularity is limited to {o.MaxDailyBuckets} days; use week or month.");
        RuleFor(p => p.Granularity).IsInEnum();
        RuleFor(p => p.GroupBy).IsInEnum();
        RuleFor(p => p.VehicleClass).IsInEnum();
        RuleFor(p => p.Top).InclusiveBetween(1, 500);
    }
}

/// <summary>What every report needs: the read model, the clock (local calendar), names, options and the parameter validator.</summary>
internal sealed class ReportContext(
    IReportingStore store,
    IClock clock,
    IReportLabels labels,
    IOptions<ReportingOptions> options,
    IValidator<ReportParameters> validator)
{
    public IReportingStore Store => store;

    public IClock Clock => clock;

    public IReportLabels Labels => labels;

    public ReportingOptions Options => options.Value;

    public IValidator<ReportParameters> Validator => validator;

    public ReportPeriod Period(ReportParameters p)
    {
        var to = p.To ?? clock.Today;
        var from = p.From ?? to.AddDays(-(Options.DefaultPeriodDays - 1));
        return new ReportPeriod(from, to, clock.TimeZone);
    }
}

/// <summary>
/// BRIDGE (spec §12, #5) — the ABSTRACTION side: a report knows WHAT to compute; HOW it is written (PDF, Excel, CSV, JSON)
/// is delegated to the <see cref="IReportExporter"/> it holds (the IMPLEMENTOR side). The two hierarchies vary independently:
/// 7 reports × 4 formats with 7 + 4 classes, no class per combination (combined at run time by <see cref="ReportFactory"/>).
/// </summary>
internal abstract class Report(IReportExporter exporter)
{
    /// <summary>The bridge to the implementor.</summary>
    protected IReportExporter Exporter { get; } = exporter;

    public ReportFormat Format => Exporter.Format;

    public abstract ReportKind Kind { get; }

    public abstract string Title { get; }

    public abstract Task<Result<ReportFile>> GenerateAsync(ReportParameters parameters, CancellationToken cancellationToken = default);
}

/// <summary>
/// TEMPLATE METHOD (spec §12, #15 — second use, after Maintenance's work orders). <see cref="GenerateAsync"/> is sealed and
/// fixes the algorithm: ValidateParameters → CollectData → Aggregate → BuildReportModel → Export (through the Bridge).
/// A concrete report overrides only <see cref="CollectDataAsync"/> and <see cref="Aggregate"/>; validation, the common header
/// (title, scope, period, filters, generation time) and the export are the same for all.
/// </summary>
/// <typeparam name="TData">What the report reads from the read model.</typeparam>
internal abstract class ReportGenerator<TData>(IReportExporter exporter, ReportContext context) : Report(exporter)
{
    public const string StepValidate = "ValidateParameters";
    public const string StepCollect = "CollectData";
    public const string StepAggregate = "Aggregate";
    public const string StepBuild = "BuildReportModel";
    public const string StepExport = "Export";

    private readonly List<string> _executedSteps = [];

    protected ReportContext Context { get; } = context;

    /// <summary>The steps run by the last <see cref="GenerateAsync"/> (diagnostics, tests).</summary>
    public IReadOnlyList<string> ExecutedSteps => _executedSteps;

    /// <summary>The template method.</summary>
    public sealed override async Task<Result<ReportFile>> GenerateAsync(ReportParameters parameters, CancellationToken cancellationToken = default)
    {
        _executedSteps.Clear();

        var invalid = ValidateParameters(parameters);
        if (invalid is not null) return Result.Failure<ReportFile>(invalid);

        var period = Context.Period(parameters);
        var data = await Step(StepCollect, () => CollectDataAsync(parameters, period, cancellationToken));
        var body = Step(StepAggregate, () => Aggregate(data, parameters, period));
        var document = await Step(StepBuild, () => BuildReportModelAsync(body, parameters, period, cancellationToken));
        return Step(StepExport, () => Export(document));
    }

    // ---- The two steps a report provides ----

    /// <summary>Reads what the report needs from the read model (scope and period already resolved).</summary>
    protected abstract Task<TData> CollectDataAsync(ReportParameters parameters, ReportPeriod period, CancellationToken cancellationToken);

    /// <summary>Computes the figures and tables.</summary>
    protected abstract ReportBody Aggregate(TData data, ReportParameters parameters, ReportPeriod period);

    // ---- Fixed steps ----

    private Error? ValidateParameters(ReportParameters parameters)
    {
        _executedSteps.Add(StepValidate);
        var result = Context.Validator.Validate(parameters);
        if (result.IsValid) return null;

        var details = result.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());
        return Error.Validation("Reporting.InvalidParameters", "The report parameters are not valid.", details);
    }

    private async Task<ReportDocument> BuildReportModelAsync(ReportBody body, ReportParameters p, ReportPeriod period, CancellationToken ct)
    {
        var filters = new List<KeyValuePair<string, string>>
        {
            new("Perioada", $"{period.From:dd.MM.yyyy} – {period.To:dd.MM.yyyy}"),
            new("Firma", await Context.Labels.PartnerAsync(p.PartnerId, ct))
        };
        if (p.LocationId is not null) filters.Add(new("Locația", await Context.Labels.LocationAsync(p.LocationId, ct)));
        if (p.VehicleClass is not null) filters.Add(new("Clasa", p.VehicleClass.Value.ToString()));
        if (p.VehicleId is { } vehicleId)
        {
            var vehicle = await Context.Store.FirstOrDefaultAsync(Context.Store.Vehicles.Where(v => v.Id == vehicleId), ct);
            filters.Add(new("Vehiculul", vehicle?.Label ?? vehicleId.ToString()));
        }

        filters.Add(new("Granularitate", ReportNames.Granularity(p.Granularity)));

        var now = Context.Clock.UtcNow;
        return new ReportDocument(
            Kind, Title, filters[1].Value, period.From, period.To, Context.Options.Currency, now, Context.Clock.ToLocal(now),
            filters, body.Kpis, body.Sections, body.Notes ?? []);
    }

    private Result<ReportFile> Export(ReportDocument document) => Exporter.Export(document);

    private T Step<T>(string name, Func<T> step)
    {
        _executedSteps.Add(name);
        return step();
    }
}

/// <summary>Creates a report of a kind bound to the exporter of a format — any report, any format.</summary>
internal interface IReportFactory
{
    Report Create(ReportKind kind, ReportFormat format);
}

internal sealed class ReportFactory(IEnumerable<IReportExporter> exporters, ReportContext context) : IReportFactory
{
    public Report Create(ReportKind kind, ReportFormat format)
    {
        var exporter = exporters.Single(e => e.Format == format);
        return kind switch
        {
            ReportKind.Occupancy => new OccupancyReport(exporter, context),
            ReportKind.Revenue => new RevenueReport(exporter, context),
            ReportKind.MaintenanceCosts => new MaintenanceCostReport(exporter, context),
            ReportKind.Damages => new DamageReport(exporter, context),
            ReportKind.Extras => new ExtrasReport(exporter, context),
            ReportKind.Cancellations => new CancellationNoShowReport(exporter, context),
            ReportKind.WeeklySummary => new WeeklySummaryReport(exporter, context),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown report.")
        };
    }
}

/// <summary>BRIDGE — the IMPLEMENTOR side: writes any <see cref="ReportDocument"/> in one format.</summary>
internal interface IReportExporter
{
    ReportFormat Format { get; }

    ReportFile Export(ReportDocument document);
}
