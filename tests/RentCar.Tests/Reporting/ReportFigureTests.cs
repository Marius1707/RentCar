using System.Text.Json;
using RentCar.Modules.Reporting.Application.Reports;
using RentCar.Modules.Reporting.Domain.Documents;
using RentCar.Modules.Reporting.Domain.ReadModel;
using static RentCar.Tests.Reporting.ReportingHarness;

namespace RentCar.Tests.Reporting;

/// <summary>
/// One week of activity (23–29 Nov 2026) for two companies, with the figures every report must show.
/// A1 (Economy, Centru) · A2 (Van, Aeroport) — company A; B1 — company B.
/// </summary>
internal sealed class ReportingScenario
{
    public static readonly Guid CustomerTwo = Guid.Parse("0193a1b2-0000-7000-8000-0000000c0002");

    public ReportingScenario()
    {
        var h = Harness;
        A1 = h.AddVehicle(registration: "A1", vehicleClass: VehicleClass.Economy, locationId: LocationA);
        A2 = h.AddVehicle(registration: "A2", vehicleClass: VehicleClass.Van, locationId: LocationB, status: "InService");
        B1 = h.AddVehicle(registration: "B1", partnerId: PartnerB, locationId: LocationB);

        // Completed: 1000 base + 300 GPS; an extension of 200 was refunded; 150 fuel + 400 damage after the return → net 1850
        Completed = h.AddBooking(A1, h.Local(11, 23, 10), h.Local(11, 25, 10), "Completed", total: 1300m, paid: 1500m, refunded: 200m, closedAt: h.Local(11, 25, 11),
            lines: [new("Base", "2 zile", 1000m), new("Extra", "GPS", 300m, "Gps")], extras: [new(ExtraType.Gps, 1)],
            charges: [new("Fuel", "Combustibil", 150m), new("Damage", "Zgârietură", 400m)]);
        // Completed with two extras → GPS 300, child seats 2 × 100
        h.AddBooking(A1, h.Local(11, 26, 10), h.Local(11, 27, 10), "Completed", total: 1000m, paid: 1000m, closedAt: h.Local(11, 27, 11),
            lines: [new("Base", "1 zi", 500m), new("Extra", "GPS", 300m, "Gps"), new("Extra", "Scaune", 200m, "ChildSeat")],
            extras: [new(ExtraType.Gps, 1), new(ExtraType.ChildSeat, 2)]);
        // Cancelled: paid 800, penalty 200, refund 600 → net 200
        h.AddBooking(A2, h.Local(11, 26, 9), h.Local(11, 27, 9), "Cancelled", total: 800m, paid: 800m, refunded: 600m, closedAt: h.Local(11, 24, 12),
            charges: [new("CancellationPenalty", "Penalizare", 200m)], customerId: CustomerTwo);
        // No-show: penalty 100, nothing refunded (cash never paid)
        h.AddBooking(A2, h.Local(11, 27, 9), h.Local(11, 28, 9), "NoShow", total: 400m, paid: 100m, closedAt: h.Local(11, 27, 10),
            charges: [new("NoShowPenalty", "Penalizare", 100m)]);
        h.AddBooking(A2, h.Local(11, 28, 9), h.Local(11, 29, 9), "Expired", total: 400m);
        // Outside the week, and another company
        h.AddBooking(A1, h.Local(11, 9, 10), h.Local(11, 10, 10), "Completed", total: 999m, closedAt: h.Local(11, 10, 11));
        h.AddBooking(A1, h.Local(10, 14, 10), h.Local(10, 15, 10), "Completed", total: 1000m, closedAt: h.Local(10, 15, 11));
        h.AddBooking(B1, h.Local(11, 25, 10), h.Local(11, 26, 10), "Completed", total: 500m, closedAt: h.Local(11, 26, 11));

        // Damages: at the return (charged 400, in the booking's fees), late (charged 250 separately), one still estimated
        h.Store.DamageList.Add(Damage(A1, Completed.Id, CustomerId, isLate: false, "Charged", 400m, 400m, h.Local(11, 25, 11)));
        h.Store.DamageList.Add(Damage(A1, Completed.Id, CustomerId, isLate: true, "Charged", 250m, 250m, h.Local(11, 27, 12)));
        h.Store.DamageList.Add(Damage(A2, null, CustomerTwo, isLate: false, "Estimated", 300m, null, h.Local(11, 28, 12)));

        // Maintenance: A2 900 (2 days in service), A1 300
        h.Store.WorkOrderList.Add(WorkOrderFact.Create(Guid.NewGuid(), PartnerA, A2.Id, "WO-1", "Repair", "Frâne", 900m, "MDL", h.Local(11, 26, 12)));
        h.Store.WorkOrderList.Add(WorkOrderFact.Create(Guid.NewGuid(), PartnerA, A1.Id, "WO-2", "ScheduledService", "Revizie", 300m, "MDL", h.Local(11, 28, 12)));
        h.Store.StatusChangeList.Add(VehicleStatusChange.From(new VehicleStatusChangedIntegrationEvent(A2.Id, PartnerA, "Available", "InService", null, h.Local(11, 24, 12))));
        h.Store.StatusChangeList.Add(VehicleStatusChange.From(new VehicleStatusChangedIntegrationEvent(A2.Id, PartnerA, "InService", "Available", null, h.Local(11, 26, 12))));

        // Cash: +1500 −200 −600 +550 (deposit kept for fuel + damage) in the week; +800 before the week
        h.Store.CashList.Add(CashMovement.Create(Guid.NewGuid(), CashMovementKinds.Payment, Completed.Id, PartnerA, 1500m, "MDL", "Card", h.Local(11, 23, 9)));
        h.Store.CashList.Add(CashMovement.Create(Guid.NewGuid(), CashMovementKinds.Refund, Completed.Id, PartnerA, 200m, "MDL", "Card", h.Local(11, 24, 9)));
        h.Store.CashList.Add(CashMovement.Create(Guid.NewGuid(), CashMovementKinds.Refund, Guid.NewGuid(), PartnerA, 600m, "MDL", "Card", h.Local(11, 24, 12)));
        h.Store.CashList.Add(CashMovement.Create(Guid.NewGuid(), CashMovementKinds.DepositCapture, Completed.Id, PartnerA, 550m, "MDL", "Card", h.Local(11, 25, 11)));
        h.Store.CashList.Add(CashMovement.Create(Guid.NewGuid(), CashMovementKinds.Payment, Guid.NewGuid(), PartnerA, 800m, "MDL", "Card", h.Local(11, 20, 9)));
    }

    public ReportingHarness Harness { get; } = new();
    public VehicleFact A1 { get; }
    public VehicleFact A2 { get; }
    public VehicleFact B1 { get; }
    public BookingFact Completed { get; }

    public static ReportParameters Week(Guid? partnerId = null, RevenueGrouping groupBy = RevenueGrouping.Vehicle) =>
        new(new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 29), partnerId, GroupBy: groupBy);

    public async Task<JsonElement> JsonAsync(ReportKind kind, ReportParameters parameters)
    {
        var result = await Harness.Factory.Create(kind, ReportFormat.Json).GenerateAsync(parameters);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        return JsonDocument.Parse(result.Value.Content).RootElement.Clone();
    }

    private DamageFact Damage(VehicleFact vehicle, Guid? bookingId, Guid customerId, bool isLate, string status, decimal estimate, decimal? approved, DateTime openedAt) =>
        DamageFact.FromSnapshot(new DamageCaseSnapshot(Guid.NewGuid(), vehicle.PartnerId, vehicle.Id, bookingId, customerId, "Ușă: zgârietură", 2, isLate, status,
            estimate, estimate, approved, status == "Charged" ? approved ?? 0m : 0m, "MDL", openedAt, approved is null ? null : openedAt.AddHours(1), status == "Charged" ? openedAt.AddHours(2) : null));
}

internal static class JsonReportExtensions
{
    public static decimal Kpi(this JsonElement report, string key) => report.GetProperty("kpis").GetProperty(key).GetDecimal();

    public static JsonElement Section(this JsonElement report, string key) =>
        report.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("key").GetString() == key);

    public static JsonElement Row(this JsonElement section, string column, string value) =>
        section.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty(column).GetString() == value);
}

public sealed class ReportFigureTests
{
    private readonly ReportingScenario _s = new();

    [Fact]
    public async Task Revenue_of_the_company_by_category_and_by_class()
    {
        var report = await _s.JsonAsync(ReportKind.Revenue, ReportingScenario.Week(PartnerA, RevenueGrouping.Class));

        // 1850 (completed) + 1000 (completed, extras) + 200 (cancellation penalty) + 100 (no-show penalty) + 250 (late damage)
        Assert.Equal(3400m, report.Kpi("netRevenue"));
        Assert.Equal(1200m + 500m + 600m, report.Kpi("rental"));   // 1000 − 300 + 200 refunded, 1000 − 500, 600 refunded on the cancellation
        Assert.Equal(800m, report.Kpi("extras"));
        Assert.Equal(150m, report.Kpi("fees"));
        Assert.Equal(650m, report.Kpi("damages"));
        Assert.Equal(300m, report.Kpi("penalties"));
        Assert.Equal(800m, report.Kpi("refunds"));
        Assert.Equal(4, report.Kpi("bookings"));
        Assert.Equal(1250m, report.Kpi("cashCollected")); // 1500 − 200 − 600 + 550

        var byClass = report.Section("byGroup");
        Assert.Equal(3100m, byClass.Row("name", "Economy").GetProperty("net").GetDecimal());
        Assert.Equal(300m, byClass.Row("name", "Van").GetProperty("net").GetDecimal());
        Assert.Equal(3400m, byClass.GetProperty("totals").GetProperty("net").GetDecimal());
    }

    [Fact]
    public async Task Revenue_without_a_company_is_global_and_can_be_grouped_by_location_or_partner()
    {
        var global = await _s.JsonAsync(ReportKind.Revenue, ReportingScenario.Week(groupBy: RevenueGrouping.Partner));
        var byLocation = await _s.JsonAsync(ReportKind.Revenue, ReportingScenario.Week(PartnerA, RevenueGrouping.Location));

        Assert.Equal(3900m, global.Kpi("netRevenue"));
        Assert.Equal(500m, global.Section("byGroup").Row("name", "Firma B").GetProperty("net").GetDecimal());
        Assert.Equal(3100m, byLocation.Section("byGroup").Row("name", "Centru, Chișinău").GetProperty("net").GetDecimal());
    }

    [Fact]
    public async Task Occupancy_per_day_and_per_vehicle()
    {
        var report = await _s.JsonAsync(ReportKind.Occupancy, ReportingScenario.Week(PartnerA));

        // A1: 48 h + 24 h booked of 168 h; A2: nothing (cancelled / no-show / expired) → 72 / 336
        Assert.Equal(21.43m, report.Kpi("occupancy"));
        Assert.Equal(42.86m, report.Section("byVehicle").Row("vehicle", "A1 (Skoda Fabia)").GetProperty("occupancy").GetDecimal());
        var monday = report.Section("byPeriod").Row("period", "2026-11-23");
        Assert.Equal(14m, monday.GetProperty("occupiedHours").GetDecimal()); // 10:00 – 24:00
        Assert.Equal(7, report.Section("byPeriod").GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task Maintenance_costs_flag_the_vehicle_whose_upkeep_eats_its_revenue()
    {
        var report = await _s.JsonAsync(ReportKind.MaintenanceCosts, ReportingScenario.Week(PartnerA));

        Assert.Equal(1200m, report.Kpi("maintenanceCost"));
        Assert.Equal(1, report.Kpi("saleCandidates"));
        var a2 = report.Section("byVehicle").Row("vehicle", "A2 (Skoda Fabia)");
        Assert.Equal("DA", a2.GetProperty("saleCandidate").GetString());
        Assert.Equal(300m, a2.GetProperty("costToRevenue").GetDecimal()); // 900 / 300 (two penalties)
        Assert.Equal(2.0m, a2.GetProperty("serviceDays").GetDecimal());
        var a1 = report.Section("byVehicle").Row("vehicle", "A1 (Skoda Fabia)");
        Assert.Equal("nu", a1.GetProperty("saleCandidate").GetString());
        Assert.Equal(9.68m, a1.GetProperty("costToRevenue").GetDecimal()); // 300 / 3100
    }

    [Fact]
    public async Task Damages_per_client_and_vehicle_with_what_was_recovered()
    {
        var report = await _s.JsonAsync(ReportKind.Damages, ReportingScenario.Week(PartnerA));

        Assert.Equal(3, report.Kpi("damages"));
        Assert.Equal(950m, report.Kpi("cost"));
        Assert.Equal(650m, report.Kpi("recovered"));
        Assert.Equal(68.42m, report.Kpi("recoveryRate"));
        Assert.Equal(1, report.Kpi("openCases"));
        var vehicleA1 = report.Section("byVehicle").Row("vehicle", "A1 (Skoda Fabia)");
        Assert.Equal(2, vehicleA1.GetProperty("damages").GetInt32());
        Assert.Equal(100m, vehicleA1.GetProperty("recoveryRate").GetDecimal());
        Assert.Equal(2, report.Section("byCustomer").GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task Top_extras_by_revenue()
    {
        var report = await _s.JsonAsync(ReportKind.Extras, ReportingScenario.Week(PartnerA));

        Assert.Equal(800m, report.Kpi("extrasRevenue"));
        var rows = report.Section("topExtras").GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal("Gps", rows[0].GetProperty("type").GetString());
        Assert.Equal(2, rows[0].GetProperty("bookings").GetInt32());
        Assert.Equal(600m, rows[0].GetProperty("revenue").GetDecimal());
        Assert.Equal(75m, rows[0].GetProperty("revenueShare").GetDecimal());
        Assert.Equal("ChildSeat", rows[1].GetProperty("type").GetString());
        Assert.Equal(2, rows[1].GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task Cancellation_and_no_show_rates_of_the_bookings_picking_up_in_the_period()
    {
        var report = await _s.JsonAsync(ReportKind.Cancellations, ReportingScenario.Week(PartnerA));

        // picking up in the week: 2 completed, 1 cancelled, 1 no-show (the expired one was never paid)
        Assert.Equal(4, report.Kpi("bookings"));
        Assert.Equal(25m, report.Kpi("cancellationRate"));
        Assert.Equal(25m, report.Kpi("noShowRate"));
        Assert.Equal(300m, report.Kpi("penalties"));
        Assert.Equal(50m, report.Section("byClass").Row("class", "Van").GetProperty("cancellationRate").GetDecimal());
    }

    [Fact]
    public async Task Filters_by_location_class_and_vehicle_narrow_the_figures()
    {
        var byVehicle = await _s.JsonAsync(ReportKind.Revenue, ReportingScenario.Week(PartnerA) with { VehicleId = _s.A2.Id });
        var byClass = await _s.JsonAsync(ReportKind.Revenue, ReportingScenario.Week(PartnerA) with { VehicleClass = VehicleClass.Economy });
        var byLocation = await _s.JsonAsync(ReportKind.Occupancy, ReportingScenario.Week(PartnerA) with { LocationId = LocationB });

        Assert.Equal(300m, byVehicle.Kpi("netRevenue"));
        Assert.Equal(3100m, byClass.Kpi("netRevenue"));
        Assert.Equal(1, byLocation.Kpi("vehicles"));
        Assert.Equal(0m, byLocation.Kpi("occupancy"));
    }
}
