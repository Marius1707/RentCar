using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using NSubstitute;
using RentCar.Modules.Reporting.Application;
using RentCar.Modules.Reporting.Application.Reports;
using RentCar.Modules.Reporting.Domain.Calculations;
using RentCar.Modules.Reporting.Domain.Documents;
using RentCar.Shared.Results;
using static RentCar.Tests.Reporting.ReportingHarness;

namespace RentCar.Tests.Reporting;

/// <summary>BRIDGE: every report goes to every format, through the same exporter instances (no class per combination).</summary>
public sealed class ReportBridgeTests
{
    public static TheoryData<ReportKind, ReportFormat> AllCombinations()
    {
        var data = new TheoryData<ReportKind, ReportFormat>();
        foreach (var kind in Enum.GetValues<ReportKind>())
        foreach (var format in Enum.GetValues<ReportFormat>())
            data.Add(kind, format);
        return data;
    }

    private static ReportingHarness Scenario()
    {
        var h = new ReportingHarness();
        var car = h.AddVehicle(registration: "ABC 001");
        var van = h.AddVehicle(vehicleClass: VehicleClass.Van, registration: "VAN 777", locationId: LocationB);
        h.AddBooking(car, h.Local(11, 23, 10), h.Local(11, 25, 10), "Completed", total: 1300m, paid: 1300m, closedAt: h.Local(11, 25, 11),
            lines: [new("Base", "2 zile", 1000m), new("Extra", "GPS", 300m, "Gps")], extras: [new(ExtraType.Gps, 1)],
            charges: [new("Fuel", "Combustibil", 150m), new("Damage", "Zgârietură", 400m)]);
        h.AddBooking(van, h.Local(11, 26, 9), h.Local(11, 27, 9), "Cancelled", total: 800m, paid: 800m, refunded: 600m, closedAt: h.Local(11, 24, 12),
            charges: [new("CancellationPenalty", "Penalizare", 200m)]);
        h.Store.WorkOrderList.Add(Modules.Reporting.Domain.ReadModel.WorkOrderFact.Create(Guid.NewGuid(), PartnerA, van.Id, "WO-1", "Repair", "Frâne", 900m, "MDL", h.Local(11, 24, 15)));
        h.Store.DamageList.Add(Modules.Reporting.Domain.ReadModel.DamageFact.FromSnapshot(new DamageCaseSnapshot(Guid.NewGuid(), PartnerA, car.Id, null, CustomerId,
            "Ușă: zgârietură", 2, false, "Charged", 300m, 400m, 400m, 400m, "MDL", h.Local(11, 25, 11), h.Local(11, 25, 12), h.Local(11, 25, 13))));
        return h;
    }

    [Theory]
    [MemberData(nameof(AllCombinations))]
    public async Task Every_report_exports_to_every_format(ReportKind kind, ReportFormat format)
    {
        var h = Scenario();
        var report = h.Factory.Create(kind, format);

        var result = await report.GenerateAsync(new ReportParameters(new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 29)));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        var file = result.Value;
        Assert.NotEmpty(file.Content);
        Assert.Equal(format, report.Format);
        switch (format)
        {
            case ReportFormat.Pdf:
                Assert.Equal("application/pdf", file.ContentType);
                Assert.Equal("%PDF", Encoding.ASCII.GetString(file.Content, 0, 4));
                Assert.EndsWith(".pdf", file.FileName);
                break;
            case ReportFormat.Xlsx:
                using (var workbook = new XLWorkbook(new MemoryStream(file.Content)))
                {
                    Assert.Equal("Sumar", workbook.Worksheet(1).Name);
                    Assert.True(workbook.Worksheets.Count >= 2); // + one sheet per table
                }

                Assert.EndsWith(".xlsx", file.FileName);
                break;
            case ReportFormat.Csv:
                var csv = Encoding.UTF8.GetString(file.Content);
                Assert.StartsWith("﻿" + report.Title, csv); // BOM for Excel, then the title
                Assert.Contains("Indicator,Valoare", csv);
                break;
            default:
                using (var json = JsonDocument.Parse(file.Content))
                {
                    Assert.Equal(kind.ToString(), json.RootElement.GetProperty("kind").GetString());
                    Assert.True(json.RootElement.GetProperty("sections").GetArrayLength() >= 1);
                }

                break;
        }
    }

    [Fact]
    public void The_same_exporter_instance_serves_every_report()
    {
        var h = new ReportingHarness();
        var pdfExporters = Enum.GetValues<ReportKind>().Select(k => h.Factory.Create(k, ReportFormat.Pdf)).Select(r => r.Format).Distinct().ToList();

        Assert.Equal([ReportFormat.Pdf], pdfExporters);
        Assert.Equal(4, h.Exporters.Count);                       // 4 implementors …
        Assert.Equal(7, Enum.GetValues<ReportKind>().Length);     // × 7 abstractions, combined at run time
    }

    [Fact]
    public async Task Csv_escapes_commas_and_quotes_and_xlsx_keeps_numbers_numeric()
    {
        var h = Scenario();
        h.Partners.GetLocationAsync(default).ReturnsForAnyArgs(new LocationInfo(LocationA, PartnerA, "Centru, \"Mall\"", "Str. 1", "Chișinău", "MD", null));
        var parameters = new ReportParameters(new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 29), GroupBy: RevenueGrouping.Location);

        var csv = Encoding.UTF8.GetString((await h.Factory.Create(ReportKind.Revenue, ReportFormat.Csv).GenerateAsync(parameters)).Value.Content);
        var xlsx = (await h.Factory.Create(ReportKind.Revenue, ReportFormat.Xlsx).GenerateAsync(parameters)).Value.Content;

        Assert.Contains("\"Centru, \"\"Mall\"\", Chișinău\"", csv);
        using var workbook = new XLWorkbook(new MemoryStream(xlsx));
        var sheet = workbook.Worksheets.First(s => s.Name.StartsWith("Venit pe loca"));
        var net = sheet.Row(1).CellsUsed().First(c => c.GetString() == "Venit net").Address.ColumnNumber;
        Assert.Equal(XLDataType.Number, sheet.Cell(2, net).DataType);
    }
}

/// <summary>TEMPLATE METHOD: the order of the steps is fixed by the base class; a report provides only CollectData and Aggregate.</summary>
public sealed class ReportTemplateMethodTests
{
    private sealed class RecordingExporter : IReportExporter
    {
        public List<ReportDocument> Exported { get; } = [];

        public ReportFormat Format => ReportFormat.Json;

        public ReportFile Export(ReportDocument document)
        {
            Exported.Add(document);
            return new ReportFile([1], "application/json", "x.json");
        }
    }

    /// <summary>A report that only overrides the two steps — and records when they run.</summary>
    private sealed class ProbeReport(IReportExporter exporter, ReportContext context, List<string> calls) : ReportGenerator<int>(exporter, context)
    {
        public override ReportKind Kind => ReportKind.Revenue;

        public override string Title => "Probe";

        protected override Task<int> CollectDataAsync(ReportParameters parameters, ReportPeriod period, CancellationToken cancellationToken)
        {
            calls.Add("collect");
            return Task.FromResult(42);
        }

        protected override ReportBody Aggregate(int data, ReportParameters parameters, ReportPeriod period)
        {
            calls.Add($"aggregate:{data}");
            return new ReportBody([new ReportKpi("answer", "Răspuns", data, ColumnType.Integer)], []);
        }
    }

    [Fact]
    public async Task Generate_runs_validate_collect_aggregate_build_export_in_this_order()
    {
        var h = new ReportingHarness();
        var exporter = new RecordingExporter();
        var calls = new List<string>();
        var report = new ProbeReport(exporter, h.Context, calls);

        var result = await report.GenerateAsync(new ReportParameters(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 7), PartnerA));

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [ReportGenerator<int>.StepValidate, ReportGenerator<int>.StepCollect, ReportGenerator<int>.StepAggregate, ReportGenerator<int>.StepBuild, ReportGenerator<int>.StepExport],
            report.ExecutedSteps);
        Assert.Equal(["collect", "aggregate:42"], calls); // the data of CollectData reaches Aggregate

        // BuildReportModel added the common header around the body
        var document = Assert.Single(exporter.Exported);
        Assert.Equal("Probe", document.Title);
        Assert.Equal("Firma A", document.Scope);
        Assert.Equal(new DateOnly(2026, 11, 1), document.From);
        Assert.Equal(42m, Assert.Single(document.Kpis).Value);
        Assert.Contains(document.Filters, f => f.Key == "Perioada" && f.Value == "01.11.2026 – 07.11.2026");
    }

    [Fact]
    public async Task Invalid_parameters_stop_the_template_before_CollectData()
    {
        var h = new ReportingHarness();
        var exporter = new RecordingExporter();
        var calls = new List<string>();
        var report = new ProbeReport(exporter, h.Context, calls);

        var result = await report.GenerateAsync(new ReportParameters(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 1)));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal([ReportGenerator<int>.StepValidate], report.ExecutedSteps);
        Assert.Empty(calls);
        Assert.Empty(exporter.Exported);
    }

    [Fact]
    public async Task Daily_granularity_over_a_long_period_is_refused()
    {
        var h = new ReportingHarness();

        var result = await h.Factory.Create(ReportKind.Occupancy, ReportFormat.Json).GenerateAsync(new ReportParameters(new DateOnly(2024, 1, 1), new DateOnly(2026, 1, 1)));

        Assert.True(result.IsFailure);
        Assert.Contains("granularity", result.Error.Details!.Keys);
    }

    [Fact]
    public void The_template_method_is_sealed_and_reports_only_override_the_two_steps()
    {
        var generate = typeof(ReportGenerator<int>).GetMethod(nameof(Report.GenerateAsync))!;
        Assert.True(generate.IsFinal); // sealed override: the order cannot be changed

        var reportTypes = typeof(ReportGenerator<>).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.BaseType is { IsGenericType: true } b && b.GetGenericTypeDefinition() == typeof(ReportGenerator<>))
            .ToList();
        Assert.Equal(7, reportTypes.Count);
        foreach (var type in reportTypes)
        {
            var overridden = type.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)
                .Where(m => m.IsVirtual && m.GetBaseDefinition().DeclaringType != type)
                .Select(m => m.Name)
                .OrderBy(n => n)
                .ToList();
            Assert.Equal(["Aggregate", "CollectDataAsync"], overridden);
        }
    }

    [Fact]
    public async Task Without_a_period_the_report_covers_the_last_30_local_days()
    {
        var h = new ReportingHarness();
        var exporter = new RecordingExporter();
        var report = new ProbeReport(exporter, h.Context, []);

        await report.GenerateAsync(new ReportParameters());

        var document = Assert.Single(exporter.Exported);
        Assert.Equal(new DateOnly(2026, 11, 30), document.To);
        Assert.Equal(new DateOnly(2026, 11, 1), document.From);
    }
}
