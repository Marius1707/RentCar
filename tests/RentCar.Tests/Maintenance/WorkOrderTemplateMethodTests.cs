using NSubstitute;
using RentCar.Modules.Maintenance.Application;
using RentCar.Modules.Maintenance.Application.Processes;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Results;
using static RentCar.Tests.Maintenance.MaintenanceHarness;

namespace RentCar.Tests.Maintenance;

/// <summary>TEMPLATE METHOD: the fixed order of the steps, the steps each kind overrides, the hooks, the waiting points.</summary>
public sealed class WorkOrderTemplateMethodTests
{
    private static readonly WorkOrderStep[] AllSteps = Enum.GetValues<WorkOrderStep>();

    private static CreateWorkOrderRequest Request(WorkOrderKind kind, string? task = null, DateTime? start = null) =>
        new(kind, VehicleId, task is null ? $"Lucrare {kind}" : null, "test", start, null, null, task);

    private static void QualityCheckPasses(MaintenanceHarness h, int mileage = 28_510) =>
        h.Inspections.GetAsync(QualityInspectionId, Arg.Any<CancellationToken>()).Returns(new MaintenanceInspectionInfo(QualityInspectionId, VehicleId, true, mileage, []));

    /// <summary>Drives an order to the end with the usual inputs.</summary>
    private static async Task<WorkOrder> CompleteAsync(MaintenanceHarness h, CreateWorkOrderRequest request, bool needsDiagnosis)
    {
        var (order, _) = TestOk(await h.WorkOrders.CreateAsync(request));
        if (!order.IsAssigned) TestOk(await h.WorkOrders.AssignAsync(order.Id, new AssignmentRequest(null, MechanicId, null)));
        if (needsDiagnosis && order.Diagnosis is null) TestOk(await h.WorkOrders.DiagnoseAsync(order.Id, new DiagnosisRequest("Plăcuțe uzate")));
        TestOk(await h.WorkOrders.ReportWorkAsync(order.Id, new WorkReportRequest(2m, "Lucrare efectuată")));
        QualityCheckPasses(h);
        var (_, progress) = TestOk(await h.WorkOrders.AdvanceAsync(order.Id));
        Assert.True(progress.IsClosed, progress.WaitingFor);
        return order;
    }

    [Fact]
    public void The_template_method_cannot_be_overridden()
    {
        var execute = typeof(WorkOrderProcess).GetMethod(nameof(WorkOrderProcess.ExecuteAsync))!;

        Assert.False(execute.IsVirtual);
        Assert.True(typeof(WorkOrderProcess).GetMethod("PerformWorkAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.IsAbstract);
    }

    [Fact]
    public async Task Repair_goes_through_every_step_in_order()
    {
        var h = new MaintenanceHarness();

        var order = await CompleteAsync(h, Request(WorkOrderKind.Repair), needsDiagnosis: true);

        Assert.Equal(AllSteps, order.Steps.Select(s => s.Step));
        Assert.All(order.Steps, s => Assert.Equal(StepState.Done, s.State));
        Assert.Equal(WorkOrderStatus.Closed, order.Status);
    }

    [Fact]
    public async Task Tyre_change_skips_the_diagnosis_and_uses_the_own_workshop()
    {
        var h = new MaintenanceHarness();
        h.FleetPlan();

        var order = await CompleteAsync(h, Request(WorkOrderKind.TireChange, "TYRES"), needsDiagnosis: false);

        Assert.Equal(AllSteps, order.Steps.Select(s => s.Step));
        Assert.Equal(StepState.Skipped, order.Steps.Single(s => s.Step == WorkOrderStep.Diagnose).State);
        Assert.False(order.IsExternal);
        Assert.Equal(350m, order.HourlyRate); // internal rate, assigned by the subclass' ScheduleWorkshop
        Assert.Contains(h.Repository.Records, r => r.TaskCode == "TYRES");
    }

    [Fact]
    public async Task Scheduled_service_adds_the_plan_parts_and_records_the_service_for_the_next_due_date()
    {
        var h = new MaintenanceHarness();
        h.FleetPlan();

        var order = await CompleteAsync(h, Request(WorkOrderKind.ScheduledService, "OIL"), needsDiagnosis: false);

        Assert.Equal(StepState.Skipped, order.Steps.Single(s => s.Step == WorkOrderStep.Diagnose).State);
        Assert.Equal(["Ulei 5W30", "Filtru ulei"], order.Parts.Select(p => p.Name));
        Assert.All(order.Parts, p => Assert.True(p.Reserved));
        Assert.Equal((750m, 700m, 1450m), (order.PartsCost, order.LaborCost, order.TotalCost)); // 5×120 + 150; 2 h × 350
        var record = Assert.Single(h.Repository.Records);
        Assert.Equal(("OIL", 28_510, order.Id), (record.TaskCode, record.Mileage, record.WorkOrderId!.Value)); // mileage from the QC inspection
    }

    [Fact]
    public async Task Damage_repair_takes_its_diagnosis_from_the_damage_case()
    {
        var h = new MaintenanceHarness();

        var order = await CompleteAsync(h, Request(WorkOrderKind.DamageRepair) with { Description = "Front/Hood: Dent 3/5", DamageCaseId = Guid.NewGuid() }, needsDiagnosis: false);

        Assert.Equal("Din cazul de daună: Front/Hood: Dent 3/5", order.Diagnosis);
        Assert.Equal(StepState.Done, order.Steps.Single(s => s.Step == WorkOrderStep.Diagnose).State);
    }

    [Fact]
    public async Task The_process_stops_at_each_step_that_waits_for_input_and_goes_on_from_there()
    {
        var h = new MaintenanceHarness();

        var (order, progress) = TestOk(await h.WorkOrders.CreateAsync(Request(WorkOrderKind.Repair)));
        Assert.Equal((WorkOrderStep.ScheduleWorkshop, WorkOrderStatus.InProgress), (progress.CurrentStep, order.Status));

        progress = TestOk(await h.WorkOrders.AssignAsync(order.Id, new AssignmentRequest(null, MechanicId, 400m))).Progress;
        Assert.Equal(WorkOrderStep.Diagnose, progress.CurrentStep);

        progress = TestOk(await h.WorkOrders.DiagnoseAsync(order.Id, new DiagnosisRequest("Alternator defect"))).Progress;
        Assert.Equal(WorkOrderStep.PerformWork, progress.CurrentStep); // ReserveParts done (no parts needed)

        progress = TestOk(await h.WorkOrders.ReportWorkAsync(order.Id, new WorkReportRequest(3m, "Alternator înlocuit"))).Progress;
        Assert.Equal(WorkOrderStep.QualityCheck, progress.CurrentStep);
        Assert.Contains(QualityInspectionId.ToString(), progress.WaitingFor);
        await h.Inspections.Received(1).StartAsync(VehicleId, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_finished_step_cannot_be_changed()
    {
        var h = new MaintenanceHarness();
        var (order, _) = TestOk(await h.WorkOrders.CreateAsync(Request(WorkOrderKind.Repair)));
        TestOk(await h.WorkOrders.AssignAsync(order.Id, new AssignmentRequest(null, MechanicId, null)));

        var again = await h.WorkOrders.AssignAsync(order.Id, new AssignmentRequest(null, Guid.NewGuid(), null));

        Assert.Equal("Maintenance.StepAlreadyDone", again.Error.Code);
    }

    [Fact]
    public async Task A_failed_quality_check_reopens_the_work()
    {
        var h = new MaintenanceHarness();
        var (order, _) = TestOk(await h.WorkOrders.CreateAsync(Request(WorkOrderKind.TireChange)));
        TestOk(await h.WorkOrders.ReportWorkAsync(order.Id, new WorkReportRequest(1m, null)));
        h.Inspections.GetAsync(QualityInspectionId, Arg.Any<CancellationToken>()).Returns(new MaintenanceInspectionInfo(QualityInspectionId, VehicleId, true, 28_500, ["Presiune anvelope: prea mică"]));

        var failed = await h.WorkOrders.AdvanceAsync(order.Id);

        Assert.Equal("Maintenance.QualityCheckFailed", failed.Error.Code);
        Assert.False(order.HasPassed(WorkOrderStep.PerformWork));
        Assert.Null(order.QualityInspectionId);
        Assert.Equal(["Presiune anvelope: prea mică"], order.QualityFindings);
        Assert.True(h.Repository.Saves > 0); // the reopened state is saved

        TestOk(await h.WorkOrders.ReportWorkAsync(order.Id, new WorkReportRequest(1.5m, "Presiune corectată")));
        QualityCheckPasses(h);
        Assert.True(TestOk(await h.WorkOrders.AdvanceAsync(order.Id)).Progress.IsClosed);
    }

    [Fact]
    public async Task A_future_order_waits_and_a_rented_car_waits_for_its_return()
    {
        var h = new MaintenanceHarness();

        var (future, progress) = TestOk(await h.WorkOrders.CreateAsync(Request(WorkOrderKind.Repair, start: Now.AddDays(2))));
        Assert.Equal(WorkOrderStep.Open, progress.CurrentStep);
        Assert.StartsWith("Programată", progress.WaitingFor);

        h.VehicleIs(28_500, "Rented");
        var (rented, rentedProgress) = TestOk(await h.WorkOrders.CreateAsync(Request(WorkOrderKind.Repair)));
        Assert.Equal(WorkOrderStep.Open, rentedProgress.CurrentStep);
        Assert.Contains("închiriat", rentedProgress.WaitingFor);
        Assert.Empty(h.Repository.Holds);
        Assert.Equal(WorkOrderStatus.Open, rented.Status);
    }

    [Fact]
    public async Task External_workshop_uses_its_rate_and_the_actual_duration_is_measured()
    {
        var h = new MaintenanceHarness();
        var workshop = Workshop.Create(PartnerId);
        workshop.Update("Auto Service SRL", "Vasile", "+373 22 111 222", "service@auto.md", "str. Uzinelor 5", 500m, "Caroserie", true);
        h.Repository.Add(workshop);
        var (order, _) = TestOk(await h.WorkOrders.CreateAsync(Request(WorkOrderKind.Repair)));

        TestOk(await h.WorkOrders.AssignAsync(order.Id, new AssignmentRequest(workshop.Id, null, null)));
        TestOk(await h.WorkOrders.DiagnoseAsync(order.Id, new DiagnosisRequest("Ușă îndoită")));
        TestOk(await h.WorkOrders.AddPartAsync(order.Id, new PartRequest("Panou ușă", "DR-1", 1, 2000m)));
        TestOk(await h.WorkOrders.ReportWorkAsync(order.Id, new WorkReportRequest(4m, "Panou înlocuit")));
        h.Time.Advance(TimeSpan.FromHours(30));
        QualityCheckPasses(h);
        TestOk(await h.WorkOrders.AdvanceAsync(order.Id));

        Assert.True(order.IsExternal);
        Assert.Equal((2000m, 2000m, 4000m), (order.PartsCost, order.LaborCost, order.TotalCost));
        Assert.Equal(30, order.ActualDuration!.Value.TotalHours);
    }

    [Fact]
    public async Task A_planned_order_needs_a_task_of_the_vehicle_plan()
    {
        var h = new MaintenanceHarness();

        var result = await h.WorkOrders.CreateAsync(Request(WorkOrderKind.ScheduledService, "TIMING_BELT"));

        Assert.Equal("Maintenance.TaskNotInPlan", result.Error.Code);
    }
}
