using System.Globalization;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RentCar.Modules.Reporting.Application.Reports;
using RentCar.Modules.Reporting.Domain.Documents;

namespace RentCar.Modules.Reporting.Infrastructure.Export;

// BRIDGE — the concrete IMPLEMENTORS. Each writes any ReportDocument; none knows which report produced it.

internal static class CellFormat
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>Human-readable text (PDF): thousands separators, % for percentages.</summary>
    public static string Display(object? value, ColumnType type) => value switch
    {
        null => "",
        decimal d when type == ColumnType.Percent => d.ToString("0.##", Invariant) + " %",
        decimal d when type == ColumnType.Money => d.ToString("#,##0.00", Invariant),
        decimal d => d.ToString("#,##0.##", Invariant),
        double d => d.ToString("#,##0.##", Invariant),
        int i => i.ToString("#,##0", Invariant),
        IFormattable f => f.ToString(null, Invariant),
        _ => value.ToString() ?? ""
    };

    /// <summary>Machine-readable text (CSV): no thousands separators, dot as decimal separator.</summary>
    public static string Raw(object? value) => value switch
    {
        null => "",
        decimal d => d.ToString("0.##", Invariant),
        double d => d.ToString("0.##", Invariant),
        IFormattable f => f.ToString(null, Invariant),
        _ => value.ToString() ?? ""
    };

    public static bool IsNumeric(ColumnType type) => type is not ColumnType.Text;
}

/// <summary>JSON (the API's default): rows as objects keyed by column, KPIs as a map — easy to chart and to test.</summary>
internal sealed class JsonReportExporter : IReportExporter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    public ReportFormat Format => ReportFormat.Json;

    public ReportFile Export(ReportDocument d)
    {
        var payload = new
        {
            kind = d.Kind.ToString(),
            d.Title,
            d.Scope,
            d.From,
            d.To,
            d.Currency,
            d.GeneratedAtUtc,
            d.GeneratedAtLocal,
            filters = d.Filters.ToDictionary(f => f.Key, f => f.Value),
            kpis = d.Kpis.ToDictionary(k => k.Key, k => k.Value),
            kpiList = d.Kpis.Select(k => new { k.Key, k.Label, k.Value, type = k.Type.ToString() }),
            sections = d.Sections.Select(s => new
            {
                s.Key,
                s.Title,
                columns = s.Columns.Select(c => new { c.Key, c.Title, type = c.Type.ToString() }),
                rows = s.Rows.Select(r => Row(s.Columns, r)),
                totals = s.Totals is null ? null : Row(s.Columns, s.Totals)
            }),
            d.Notes
        };
        return new ReportFile(JsonSerializer.SerializeToUtf8Bytes(payload, Json), "application/json", d.FileStem + ".json");
    }

    private static Dictionary<string, object?> Row(IReadOnlyList<ReportColumn> columns, IReadOnlyList<object?> cells) =>
        columns.Select((c, i) => (c.Key, Value: i < cells.Count ? cells[i] : null)).ToDictionary(x => x.Key, x => x.Value);
}

/// <summary>CSV (RFC 4180, UTF-8 with BOM for Excel): a header block, the KPIs, then each table after its title.</summary>
internal sealed class CsvReportExporter : IReportExporter
{
    public ReportFormat Format => ReportFormat.Csv;

    public ReportFile Export(ReportDocument d)
    {
        var csv = new StringBuilder();
        Line(csv, [d.Title]);
        foreach (var filter in d.Filters) Line(csv, [filter.Key, filter.Value]);
        Line(csv, ["Generat", d.GeneratedAtLocal.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)]);
        csv.AppendLine();

        Line(csv, ["Indicator", "Valoare"]);
        foreach (var kpi in d.Kpis) Line(csv, [kpi.Label, CellFormat.Raw(kpi.Value)]);

        foreach (var section in d.Sections)
        {
            csv.AppendLine();
            Line(csv, [section.Title]);
            Line(csv, section.Columns.Select(c => c.Title));
            foreach (var row in section.Rows) Line(csv, row.Select(CellFormat.Raw));
            if (section.Totals is { } totals) Line(csv, totals.Select(CellFormat.Raw));
        }

        foreach (var note in d.Notes)
        {
            csv.AppendLine();
            Line(csv, [note]);
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return new ReportFile(bytes, "text/csv; charset=utf-8", d.FileStem + ".csv");
    }

    private static void Line(StringBuilder csv, IEnumerable<string> cells) => csv.AppendLine(string.Join(",", cells.Select(Escape)));

    private static string Escape(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}

/// <summary>Excel (ClosedXML): a "Sumar" sheet (filters, KPIs, notes) and one sheet per table, with typed cells and formats.</summary>
internal sealed class ExcelReportExporter : IReportExporter
{
    private const string MoneyFormat = "#,##0.00";
    private const string NumberFormat = "#,##0.##";
    private const string PercentFormat = "0.00\" %\"";

    public ReportFormat Format => ReportFormat.Xlsx;

    public ReportFile Export(ReportDocument d)
    {
        using var workbook = new XLWorkbook();
        var summary = workbook.Worksheets.Add("Sumar");
        summary.Cell(1, 1).Value = d.Title;
        summary.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        var row = 3;
        foreach (var filter in d.Filters)
        {
            summary.Cell(row, 1).Value = filter.Key;
            summary.Cell(row, 2).Value = filter.Value;
            row++;
        }

        summary.Cell(row, 1).Value = "Generat";
        summary.Cell(row, 2).Value = d.GeneratedAtLocal;
        summary.Cell(row, 2).Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
        row += 2;

        summary.Cell(row, 1).Value = "Indicator";
        summary.Cell(row, 2).Value = $"Valoare ({d.Currency} / %)";
        summary.Range(row, 1, row, 2).Style.Font.SetBold();
        foreach (var kpi in d.Kpis)
        {
            row++;
            summary.Cell(row, 1).Value = kpi.Label;
            Write(summary.Cell(row, 2), kpi.Value, kpi.Type);
        }

        foreach (var note in d.Notes)
        {
            row += 2;
            summary.Cell(row, 1).Value = note;
            summary.Cell(row, 1).Style.Font.SetItalic();
        }

        summary.Column(1).AdjustToContents(1, 200);
        summary.Column(2).AdjustToContents();

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Sumar" };
        foreach (var section in d.Sections)
        {
            var sheet = workbook.Worksheets.Add(SheetName(section.Title, names));
            for (var c = 0; c < section.Columns.Count; c++) sheet.Cell(1, c + 1).Value = section.Columns[c].Title;
            sheet.Row(1).Style.Font.SetBold();

            var r = 2;
            foreach (var cells in section.Rows) WriteRow(sheet, r++, section.Columns, cells);
            if (section.Totals is { } totals)
            {
                WriteRow(sheet, r, section.Columns, totals);
                sheet.Row(r).Style.Font.SetBold();
            }

            if (section.Rows.Count > 0) sheet.Range(1, 1, 1 + section.Rows.Count, section.Columns.Count).SetAutoFilter(); // data rows only, not the totals
            sheet.SheetView.FreezeRows(1);
            sheet.Columns().AdjustToContents(1, 500);
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new ReportFile(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", d.FileStem + ".xlsx");
    }

    private static void WriteRow(IXLWorksheet sheet, int row, IReadOnlyList<ReportColumn> columns, IReadOnlyList<object?> cells)
    {
        for (var c = 0; c < columns.Count && c < cells.Count; c++) Write(sheet.Cell(row, c + 1), cells[c], columns[c].Type);
    }

    private static void Write(IXLCell cell, object? value, ColumnType type)
    {
        switch (value)
        {
            case null:
                return;
            case decimal d:
                cell.Value = d;
                break;
            case int i:
                cell.Value = i;
                break;
            case double x:
                cell.Value = x;
                break;
            default:
                cell.Value = value.ToString();
                return;
        }

        cell.Style.NumberFormat.Format = type switch
        {
            ColumnType.Money => MoneyFormat,
            ColumnType.Percent => PercentFormat,
            ColumnType.Integer => "0",
            _ => NumberFormat
        };
    }

    /// <summary>Excel: ≤ 31 characters, no []:*?/\ and unique.</summary>
    private static string SheetName(string title, HashSet<string> used)
    {
        var clean = new string(title.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray()).Trim();
        clean = clean.Length > 28 ? clean[..28] : clean;
        var name = clean;
        for (var n = 2; !used.Add(name); n++) name = $"{clean} {n}";
        return name;
    }
}

/// <summary>PDF (QuestPDF): header with title, scope and filters, the KPIs, the tables (landscape when wide), notes, page numbers.</summary>
internal sealed class PdfReportExporter : IReportExporter
{
    public ReportFormat Format => ReportFormat.Pdf;

    public ReportFile Export(ReportDocument d)
    {
        var wide = d.Sections.Any(s => s.Columns.Count > 6);
        var pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(wide ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(t => t.FontSize(8.5f));

            page.Header().Column(col =>
            {
                col.Item().Text($"RentCar — {d.Title}").Bold().FontSize(15);
                col.Item().Text(string.Join("   ·   ", d.Filters.Select(f => $"{f.Key}: {f.Value}"))).FontColor(Colors.Grey.Darken2);
                col.Item().Text($"Generat: {d.GeneratedAtLocal:dd.MM.yyyy HH:mm}  ·  Sume în {d.Currency}").FontColor(Colors.Grey.Darken1).FontSize(7.5f);
                col.Item().PaddingTop(4).LineHorizontal(0.75f).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().PaddingTop(8).Column(col =>
            {
                col.Spacing(10);
                if (d.Kpis.Count > 0)
                {
                    col.Item().Table(table =>
                    {
                        const int perRow = 4;
                        table.ColumnsDefinition(c =>
                        {
                            for (var i = 0; i < perRow; i++) c.RelativeColumn();
                        });
                        foreach (var kpi in d.Kpis)
                        {
                            table.Cell().Padding(2).Border(0.5f).BorderColor(Colors.Grey.Lighten2).Background(Colors.Grey.Lighten4).Padding(5).Column(k =>
                            {
                                k.Item().Text(kpi.Label).FontSize(7.5f).FontColor(Colors.Grey.Darken2);
                                k.Item().Text(CellFormat.Display(kpi.Value, kpi.Type) + (kpi.Type == ColumnType.Money ? $" {d.Currency}" : "")).Bold().FontSize(11);
                            });
                        }
                    });
                }

                foreach (var section in d.Sections)
                {
                    col.Item().PaddingTop(4).Text(section.Title).SemiBold().FontSize(10.5f);
                    if (section.Rows.Count == 0)
                    {
                        col.Item().Text("Nu există date pentru filtrele alese.").Italic().FontColor(Colors.Grey.Darken1);
                        continue;
                    }

                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            for (var i = 0; i < section.Columns.Count; i++)
                            {
                                if (i == 0 || section.Columns[i].Type == ColumnType.Text) c.RelativeColumn(2);
                                else c.RelativeColumn();
                            }
                        });
                        table.Header(h =>
                        {
                            foreach (var column in section.Columns)
                            {
                                var cell = h.Cell().Background(Colors.Grey.Lighten3).BorderBottom(0.75f).Padding(3);
                                (CellFormat.IsNumeric(column.Type) ? cell.AlignRight() : cell).Text(column.Title).SemiBold();
                            }
                        });

                        foreach (var row in section.Rows) Row(table, section.Columns, row, bold: false);
                        if (section.Totals is { } totals) Row(table, section.Columns, totals, bold: true);
                    });
                }

                foreach (var note in d.Notes) col.Item().Text(note).Italic().FontSize(7.5f).FontColor(Colors.Grey.Darken1);
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Colors.Grey.Darken1));
                t.Span("Pagina ");
                t.CurrentPageNumber();
                t.Span(" din ");
                t.TotalPages();
            });
        })).GeneratePdf();

        return new ReportFile(pdf, "application/pdf", d.FileStem + ".pdf");
    }

    private static void Row(TableDescriptor table, IReadOnlyList<ReportColumn> columns, IReadOnlyList<object?> cells, bool bold)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            var cell = table.Cell().BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten2).Padding(3);
            if (bold) cell = cell.Background(Colors.Grey.Lighten4);
            var text = (CellFormat.IsNumeric(columns[i].Type) ? cell.AlignRight() : cell).Text(CellFormat.Display(i < cells.Count ? cells[i] : null, columns[i].Type));
            if (bold) text.SemiBold();
        }
    }
}
