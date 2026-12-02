using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RentCar.Modules.Maintenance.Application;
using RentCar.Modules.Maintenance.Application.Mediation;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Results;
using static RentCar.Tests.Maintenance.MaintenanceHarness;

namespace RentCar.Tests.Maintenance;

/// <summary>Due dates (km vs. time), the MEDIATOR, the alert job and the cost / revenue indicator.</summary>
public sealed class MaintenanceMediatorAndPlanTests
{
    private static readonly PlanTask Oil = new("OIL", "Ulei", WorkOrderKind.ScheduledService, 15_000, 12, 1m, []);
    private static readonly DueThresholds Thresholds = new();
    private static readonly DateOnly Today = new(2026, 11, 30);

    // ---- Due dates ----

    [Theory]
    [InlineData(20_000, "2026-06-01", DueStatus.Ok, null)]               // 10 000 km and 6 months left
    [InlineData(29_200, "2026-06-01", DueStatus.DueSoon, "Km")]          // 800 km left
    [InlineData(20_000, "2025-12-10", DueStatus.DueSoon, "Time")]        // 10 days left
    [InlineData(30_100, "2026-06-01", DueStatus.Overdue, "Km")]          // km first
    [InlineData(20_000, "2025-11-30", DueStatus.Overdue, "Time")]        // 12 months first
    [InlineData(30_000, "2025-11-30", DueStatus.Overdue, "Km+Time")]
    public void Due_is_at_x_km_or_y_months_whichever_comes_first(int currentKm, string lastDone, DueStatus status, string? triggeredBy)
    {
        var due = DueCalculator.Compute(VehicleId, Oil, lastMileage: 15_000, DateOnly.Parse(lastDone), currentKm, Today, Thresholds);

        Assert.Equal((status, triggeredBy), (due.Status, due.TriggeredBy));
        Assert.Equal(30_000, due.DueAtKm);
        Assert.Equal(DateOnly.Parse(lastDone).AddMonths(12), due.DueOn);
        Assert.Equal(30_000 - currentKm, due.KmLeft);
    }

    [Fact]
    public void A_task_with_only_a_time_interval_ignores_the_mileage()
    {
        var tyres = new PlanTask("TYRES", "Anvelope", WorkOrderKind.TireChange, null, 6, 1m, []);

        var due = DueCalculator.Compute(VehicleId, tyres, 0, new DateOnly(2026, 6, 10), 999_999, Today, Thresholds);

        Assert.Equal((DueStatus.DueSoon, "Time", (int?)null, 10), (due.Status, due.TriggeredBy, due.KmLeft, due.DaysLeft!.Value));
    }

    [Fact]
    public async Task Due_dates_start_from_the_last_service_or_the_plan_start_and_the_most_specific_plan_wins()
    {
        var h = new MaintenanceHarness(mileage: 28_500);
        h.FleetPlan(startsOn: new DateOnly(2026, 1, 15)); // OIL 15 000 km / 12 months for the whole fleet
        h.Repository.Add(MaintenanceHarness.TestOk(MaintenancePlan.Create(PartnerId, "Octavia", null, "Skoda", "Octavia", null,
            [new PlanTask("OIL", "Ulei Octavia", WorkOrderKind.ScheduledService, 10_000, 12, 1m, [])], new DateOnly(2026, 1, 15))));
        h.Repository.Add(new ServiceRecord(PartnerId, VehicleId, "OIL", new DateOnly(2026, 3, 1), 20_000, null, "Service extern"));

        var dues = TestOk(await h.Plans.GetDuesAsync(VehicleId));

        var oil = dues.Single(d => d.TaskCode == "OIL");
        Assert.Equal("Ulei Octavia", oil.TaskName);              // model plan beats the fleet plan
        Assert.Equal((30_000, 1_500), (oil.DueAtKm!.Value, oil.KmLeft!.Value)); // 20 000 + 10 000 from the record
        var tyres = dues.Single(d => d.TaskCode == "TYRES");
        Assert.Equal(new DateOnly(2026, 7, 15), tyres.DueOn); // no record: plan start + 6 months
        Assert.Equal(DueStatus.Overdue, tyres.Status);
    }

    // ---- Mediator ----

    [Fact]
    public async Task Entering_service_takes_the_car_out_and_reassigns_the_bookings_without_notifying_when_all_moved()
    {
        var h = new MaintenanceHarness();
        h.Reassigner.ReassignAffectedBookingsAsync(default, default, default, default!).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<BookingReassignmentResult>>([Moved(Guid.NewGuid())]));

        var outcome = await h.Mediator.VehicleEnteringServiceAsync(new ServiceEntry(VehicleId, PartnerId, HoldReason.WorkOrder, Guid.NewGuid(), "Revizie", Now, Now.AddDays(1)));

        var hold = Assert.Single(h.Repository.Holds);
        Assert.Equal(outcome.HoldId, hold.Id);
        Assert.Single(hold.DomainEvents.OfType<VehicleServiceStartedIntegrationEvent>()); // → Fleet: InService
        Assert.True(Assert.Single(outcome.Bookings).Moved);
        await h.Reassigner.Received(1).ReassignAffectedBookingsAsync(VehicleId, Now, Now.AddDays(1), "Revizie", Arg.Any<CancellationToken>());
        await h.Notifications.DidNotReceiveWithAnyArgs().SendAsync(default!);
    }

    [Fact]
    public async Task A_booking_without_alternative_gets_its_client_notified_with_the_other_options()
    {
        var h = new MaintenanceHarness();
        var customerId = Guid.NewGuid();
        h.Reassigner.ReassignAffectedBookingsAsync(default, default, default, default!).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<BookingReassignmentResult>>(
            [NotMoved(Guid.NewGuid(), customerId), NotMoved(Guid.NewGuid(), Guid.NewGuid(), active: true)]));

        await h.Mediator.VehicleEnteringServiceAsync(new ServiceEntry(VehicleId, PartnerId, HoldReason.WorkOrder, Guid.NewGuid(), "Reparație", Now, Now.AddDays(1)));

        await h.Notifications.Received(1).SendAsync(
            Arg.Is<NotificationMessage>(m => m.RecipientUserId == customerId && m.Body.Contains("Dacia Logan") && m.Body.Contains("Reparație")),
            Arg.Any<CancellationToken>()); // the active rental is not notified
    }

    [Fact]
    public async Task The_car_comes_back_only_when_the_last_reason_is_released()
    {
        var h = new MaintenanceHarness();
        var order = Guid.NewGuid();
        await h.Mediator.VehicleEnteringServiceAsync(new ServiceEntry(VehicleId, PartnerId, HoldReason.WorkOrder, order, "Reparație", Now, Now.AddDays(1)));
        await h.Mediator.VehicleEnteringServiceAsync(new ServiceEntry(VehicleId, PartnerId, HoldReason.ExpiredDocuments, null, "RCA expirat", Now, Now.AddDays(365)));

        var afterWork = await h.Mediator.VehicleLeavingServiceAsync(new ServiceExit(VehicleId, HoldReason.WorkOrder, order, "Gata"));
        var afterDocuments = await h.Mediator.VehicleLeavingServiceAsync(new ServiceExit(VehicleId, HoldReason.ExpiredDocuments, null, "RCA reînnoit"));

        Assert.False(afterWork);
        Assert.True(afterDocuments);
        Assert.Single(h.Repository.Holds.SelectMany(x => x.DomainEvents).OfType<VehicleServiceStartedIntegrationEvent>()); // only the first hold
        Assert.Single(h.Repository.Holds.SelectMany(x => x.DomainEvents).OfType<VehicleServiceEndedIntegrationEvent>());   // only the last release
        Assert.All(h.Repository.Holds, x => Assert.False(x.IsOpen));
    }

    [Fact]
    public async Task Closing_a_work_order_brings_the_car_back_to_available()
    {
        var h = new MaintenanceHarness();
        var (order, _) = TestOk(await h.WorkOrders.CreateAsync(new CreateWorkOrderRequest(WorkOrderKind.TireChange, VehicleId, "Anvelope iarnă", null, null, null, null, null)));
        TestOk(await h.WorkOrders.ReportWorkAsync(order.Id, new WorkReportRequest(1m, null)));
        h.Inspections.GetAsync(QualityInspectionId, Arg.Any<CancellationToken>()).Returns(new MaintenanceInspectionInfo(QualityInspectionId, VehicleId, true, 28_500, []));

        TestOk(await h.WorkOrders.AdvanceAsync(order.Id));

        var hold = Assert.Single(h.Repository.Holds);
        Assert.False(hold.IsOpen);
        Assert.Single(hold.DomainEvents.OfType<VehicleServiceEndedIntegrationEvent>());
    }

    [Fact]
    public async Task A_work_order_waiting_for_a_rented_car_goes_on_when_the_car_is_back()
    {
        var h = new MaintenanceHarness(status: "Rented");
        var (order, progress) = TestOk(await h.WorkOrders.CreateAsync(new CreateWorkOrderRequest(WorkOrderKind.DamageRepair, VehicleId, "Reparație daună", "Rear/RearBumper: Dent 2/5", null, null, null, null, Guid.NewGuid())));
        Assert.Equal(WorkOrderStep.Open, progress.CurrentStep);
        var handler = new VehicleReturnedHandler(h.Repository, h.WorkOrders, Microsoft.Extensions.Logging.Abstractions.NullLogger<VehicleReturnedHandler>.Instance);

        await handler.HandleAsync(new VehicleInspectedIntegrationEvent(Guid.NewGuid(), InspectionKind.Return, VehicleId, Guid.NewGuid(), 28_600, 90, 1, false, Now)); // Fleet still says Rented
        Assert.Equal(WorkOrderStep.Open, order.CurrentStep);

        h.VehicleIs(28_600, "UnderInspection");
        await handler.HandleAsync(new BookingRentalCompletedIntegrationEvent(Guid.NewGuid(), VehicleId, 28_600, true, Now));
        await handler.HandleAsync(new BookingRentalCompletedIntegrationEvent(Guid.NewGuid(), VehicleId, 28_600, true, Now)); // again: no-op

        Assert.Equal(WorkOrderStep.ScheduleWorkshop, order.CurrentStep);
        Assert.Single(h.Repository.Holds); // taken out of service once
    }

    [Fact]
    public async Task Cancelling_a_started_work_order_releases_the_car()
    {
        var h = new MaintenanceHarness();
        var (order, _) = TestOk(await h.WorkOrders.CreateAsync(new CreateWorkOrderRequest(WorkOrderKind.Repair, VehicleId, "Reparație", null, null, null, null, null)));

        TestOk(await h.WorkOrders.CancelAsync(order.Id, new CancelRequest("Piesa nu există")));

        Assert.Equal(WorkOrderStatus.Cancelled, order.Status);
        Assert.False(Assert.Single(h.Repository.Holds).IsOpen);
    }

    // ---- Alert job ----

    [Fact]
    public async Task Due_services_raise_one_alert_event_per_level()
    {
        var h = new MaintenanceHarness(mileage: 14_200); // fleet plan, OIL at 15 000 km: 800 km left
        h.FleetPlan(startsOn: new DateOnly(2026, 11, 1)); // tyres in 6 months: not due

        var first = TestOk(await h.Alerts.RunAsync());
        var second = TestOk(await h.Alerts.RunAsync());

        Assert.Equal(1, first.ServiceAlerts);
        Assert.Equal(0, second.ServiceAlerts);
        var alert = Assert.Single(h.Repository.Alerts);
        Assert.Equal("DueSoon", alert.Level);
        var raised = Assert.IsType<MaintenanceAlertIntegrationEvent>(Assert.Single(alert.DomainEvents)); // Notifications decides who is told
        Assert.Equal(("ServiceDue", PartnerId, VehicleId, false), (raised.Kind, raised.PartnerId, raised.VehicleId, raised.IsCritical));
        Assert.Equal("800", raised.Data["KmLeft"]);
        Assert.Equal("ABC 123", raised.Data["RegistrationNumber"]);

        h.VehicleIs(15_100); // now overdue: a new level, a new (critical) alert
        Assert.Equal(1, TestOk(await h.Alerts.RunAsync()).ServiceAlerts);
        Assert.True(((MaintenanceAlertIntegrationEvent)h.Repository.Alerts[^1].DomainEvents.Single()).IsCritical);
    }

    [Theory]
    [InlineData(25, "30", false)]
    [InlineData(6, "7", false)]
    [InlineData(1, "1", true)]
    [InlineData(0, "1", true)]
    public async Task Expiring_documents_raise_alerts_at_30_7_and_1_days(int daysLeft, string level, bool critical)
    {
        var h = new MaintenanceHarness();
        h.Fleet.ListDocumentsExpiringAsync(default).ReturnsForAnyArgs([new FleetDocumentInfo(VehicleId, PartnerId, "ABC 123", "CASCO", "C-1", Today.AddDays(daysLeft), false)]);

        var result = TestOk(await h.Alerts.RunAsync());

        Assert.Equal(1, result.DocumentAlerts);
        var alert = Assert.Single(h.Repository.Alerts);
        Assert.Equal(level, alert.Level);
        var raised = Assert.IsType<MaintenanceAlertIntegrationEvent>(Assert.Single(alert.DomainEvents));
        Assert.Equal(("DocumentExpiry", critical), (raised.Kind, raised.IsCritical));
        Assert.Equal(("CASCO", "C-1", daysLeft.ToString(), "false"), (raised.Data["DocumentType"], raised.Data["DocumentNumber"], raised.Data["DaysLeft"], raised.Data["Expired"]));
        Assert.Equal(0, result.VehiclesBlocked); // CASCO is not mandatory
    }

    [Fact]
    public async Task A_renewed_rca_releases_the_car_at_once()
    {
        var h = new MaintenanceHarness();
        h.Fleet.ListDocumentsExpiringAsync(default).ReturnsForAnyArgs([new FleetDocumentInfo(VehicleId, PartnerId, "ABC 123", "RCA", "R-1", Today.AddDays(-1), true)]);
        h.Fleet.GetInvalidMandatoryDocumentsAsync(VehicleId, Today, Today, Arg.Any<CancellationToken>()).Returns(["RCA"]);
        TestOk(await h.Alerts.RunAsync());
        var handler = new VehicleDocumentAddedHandler(h.Repository, h.Mediator, h.Fleet, h.Clock, NullLogger<VehicleDocumentAddedHandler>.Instance);
        var renewed = new VehicleDocumentAddedIntegrationEvent(VehicleId, PartnerId, "RCA", Today, Today.AddYears(1), Now);

        await handler.HandleAsync(renewed with { Type = "CASCO" }); // RCA still missing: stays in service
        Assert.True(Assert.Single(h.Repository.Holds).IsOpen);

        h.Fleet.GetInvalidMandatoryDocumentsAsync(VehicleId, Today, Today, Arg.Any<CancellationToken>()).Returns([]);
        await handler.HandleAsync(renewed);
        await handler.HandleAsync(renewed); // redelivered by the outbox: nothing more

        var hold = Assert.Single(h.Repository.Holds);
        Assert.False(hold.IsOpen);
        Assert.Single(hold.DomainEvents.OfType<VehicleServiceEndedIntegrationEvent>()); // Fleet: Available again
    }


    [Fact]
    public async Task Expired_rca_takes_the_car_out_of_service_until_renewed()
    {
        var h = new MaintenanceHarness();
        h.Fleet.ListDocumentsExpiringAsync(default).ReturnsForAnyArgs([new FleetDocumentInfo(VehicleId, PartnerId, "ABC 123", "RCA", "R-1", Today.AddDays(-1), true)]);
        h.Fleet.GetInvalidMandatoryDocumentsAsync(VehicleId, Today, Today, Arg.Any<CancellationToken>()).Returns(["RCA"]);

        var blocked = TestOk(await h.Alerts.RunAsync());
        var again = TestOk(await h.Alerts.RunAsync());

        Assert.Equal((1, 0), (blocked.VehiclesBlocked, again.VehiclesBlocked));
        var hold = Assert.Single(h.Repository.Holds);
        Assert.Equal(HoldReason.ExpiredDocuments, hold.Reason);
        await h.Reassigner.Received(1).ReassignAffectedBookingsAsync(VehicleId, Now, Now.AddDays(365), Arg.Is<string>(r => r.Contains("RCA")), Arg.Any<CancellationToken>());

        // renewed in Fleet
        h.Fleet.ListDocumentsExpiringAsync(default).ReturnsForAnyArgs([]);
        h.Fleet.GetInvalidMandatoryDocumentsAsync(VehicleId, Today, Today, Arg.Any<CancellationToken>()).Returns([]);
        Assert.Equal(1, TestOk(await h.Alerts.RunAsync()).VehiclesReleased);
        Assert.False(hold.IsOpen);
        Assert.Single(hold.DomainEvents.OfType<VehicleServiceEndedIntegrationEvent>());
    }

    // ---- Cost / revenue ----

    [Fact]
    public async Task Cost_to_revenue_indicator_uses_the_closed_work_orders_and_the_collected_revenue()
    {
        var h = new MaintenanceHarness();
        var order = WorkOrder.Create(WorkOrderKind.Repair, PartnerId, VehicleId, "Reparație", null, Now.AddDays(-10), Now.AddDays(-9), 2m, null, Now.AddDays(-10));
        TestOk(order.AssignInternal(null, 350m));
        TestOk(order.AddPart(new WorkOrderPart("Piesă", null, 1, 1300m)));
        TestOk(order.ReportWork(2m, "ok"));
        order.Closed(Now.AddDays(-9), "MDL");
        h.Repository.Add(order);
        var rentals = new[] { Guid.NewGuid(), Guid.NewGuid() };
        h.Bookings.ListCompletedBookingsOfVehicleAsync(VehicleId, default, default).ReturnsForAnyArgs(rentals.Select(id =>
            new BookingInfo(id, PartnerId, Guid.NewGuid(), VehicleId, "Completed", Now.AddDays(-30), Now.AddDays(-27), [], 0, 100)).ToList());
        h.Revenue.GetCollectedRevenueAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2), Arg.Any<CancellationToken>()).Returns(5000m);

        var report = await h.Costs.GetAsync(VehicleId, null, null);

        Assert.Equal((2000m, 5000m, 2, 40.0m), (report.MaintenanceCost, report.Revenue, report.CompletedBookings, report.CostToRevenuePercent!.Value));
        Assert.False(report.ConsiderSelling);
        Assert.Equal(2000m, report.CostByKind[WorkOrderKind.Repair]);

        h.Revenue.GetCollectedRevenueAsync(default!).ReturnsForAnyArgs(3000m);
        var expensive = await h.Costs.GetAsync(VehicleId, null, null);
        Assert.True(expensive.ConsiderSelling); // 66.7 % ≥ 60 %
    }
}
