namespace RentCar.Modules.Reporting.Domain.Documents;

public enum ReportKind
{
    Occupancy,
    Revenue,
    MaintenanceCosts,
    Damages,
    Extras,
    Cancellations,

    /// <summary>The weekly summary e-mailed on Monday morning.</summary>
    WeeklySummary
}

public enum ReportFormat
{
    Json,
    Pdf,
    Xlsx,
    Csv
}

public enum ColumnType
{
    Text,
    Integer,
    Money,
    Percent,
    Number
}

public sealed record ReportColumn(string Key, string Title, ColumnType Type = ColumnType.Text);

/// <summary>A table: one cell per column (string, int, decimal or null), and an optional totals row.</summary>
public sealed record ReportSection(
    string Key,
    string Title,
    IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    IReadOnlyList<object?>? Totals = null);

/// <summary>A headline figure.</summary>
public sealed record ReportKpi(string Key, string Label, decimal Value, ColumnType Type);

/// <summary>What a report's Aggregate step produces: figures, tables and explanatory notes.</summary>
public sealed record ReportBody(IReadOnlyList<ReportKpi> Kpis, IReadOnlyList<ReportSection> Sections, IReadOnlyList<string>? Notes = null);

/// <summary>
/// The finished report model (BuildReportModel step): the body plus the header every report has. It is the only thing the
/// exporters (Bridge implementors) see, so any report can go to any format.
/// </summary>
public sealed record ReportDocument(
    ReportKind Kind,
    string Title,
    string Scope,
    DateOnly From,
    DateOnly To,
    string Currency,
    DateTime GeneratedAtUtc,
    DateTime GeneratedAtLocal,
    IReadOnlyList<KeyValuePair<string, string>> Filters,
    IReadOnlyList<ReportKpi> Kpis,
    IReadOnlyList<ReportSection> Sections,
    IReadOnlyList<string> Notes)
{
    public string FileStem => $"{Kind.ToString().ToLowerInvariant()}-{From:yyyyMMdd}-{To:yyyyMMdd}";
}

public sealed record ReportFile(byte[] Content, string ContentType, string FileName);
