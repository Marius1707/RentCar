using Microsoft.Extensions.Options;
using RentCar.Modules.Maintenance.Application.Mediation;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Maintenance.Application.Processes;

public enum StepOutcomeKind
{
    Done,

    /// <summary>The step needs something first (an assignment, a diagnosis, the mechanic's report …); the process stops here.</summary>
    Waiting,

    Failed
}

public sealed record StepOutcome(StepOutcomeKind Kind, string? Note = null, Error? Error = null)
{
    public static StepOutcome Done(string? note = null) => new(StepOutcomeKind.Done, note);

    public static StepOutcome Waiting(string reason) => new(StepOutcomeKind.Waiting, reason);

    public static StepOutcome Failed(Error error) => new(StepOutcomeKind.Failed, error.Message, error);
}

/// <summary>Where the process stopped.</summary>
public sealed record WorkOrderProgress(WorkOrderStep CurrentStep, bool IsClosed, string? WaitingFor);

/// <summary>Everything the steps may use (one object, so subclasses do not each declare a constructor of dependencies).</summary>
public sealed class WorkOrderProcessServices(
    IMaintenanceRepository repository,
    IMaintenanceMediator mediator,
    IMaintenanceInspectionService inspections,
    IFleetDirectory fleet,
    IClock clock,
    IOptions<MaintenanceOptions> options)
{
    public IMaintenanceRepository Repository { get; } = repository;

    public IMaintenanceMediator Mediator { get; } = mediator;

    public IMaintenanceInspectionService Inspections { get; } = inspections;

    public IFleetDirectory Fleet { get; } = fleet;

    public IClock Clock { get; } = clock;

    public MaintenanceOptions Options { get; } = options.Value;
}

/// <summary>
/// TEMPLATE METHOD (spec §12, #15). <see cref="ExecuteAsync"/> is the template method: it fixes the order of the steps —
/// Open → ScheduleWorkshop → Diagnose → ReserveParts → PerformWork → QualityCheck → Close — and cannot be overridden.
/// A subclass (scheduled service, repair, tyre change, damage repair) overrides only its specific steps
/// (<see cref="PerformWorkAsync"/> is abstract) and the hooks (<see cref="IncludesDiagnose"/>, <see cref="StandardParts"/>,
/// <see cref="RequiresParts"/>, <see cref="OnClosingAsync"/>). A work order lasts days, so the template is resumable:
/// it runs the steps not done yet and stops at the first one that waits for input; the next call goes on from there.
/// </summary>
public abstract class WorkOrderProcess(WorkOrderProcessServices services)
{
    protected WorkOrderProcessServices Services { get; } = services;

    public abstract WorkOrderKind Kind { get; }

    /// <summary>The template method.</summary>
    public async Task<Result<WorkOrderProgress>> ExecuteAsync(WorkOrder order, CancellationToken cancellationToken = default)
    {
        if (order.Kind != Kind) throw new InvalidOperationException($"{GetType().Name} runs {Kind} work orders, not {order.Kind}.");
        if (order.IsFinished) return Progress(order, null);

        foreach (var step in Enum.GetValues<WorkOrderStep>())
        {
            if (order.HasPassed(step)) continue;

            if (!IsIncluded(step))
            {
                order.MarkStep(step, StepState.Skipped, Services.Clock.UtcNow, "Nu se aplică acestui tip de lucrare");
                continue;
            }

            var outcome = step switch
            {
                WorkOrderStep.Open => await OpenAsync(order, cancellationToken),
                WorkOrderStep.ScheduleWorkshop => await ScheduleWorkshopAsync(order, cancellationToken),
                WorkOrderStep.Diagnose => await DiagnoseAsync(order, cancellationToken),
                WorkOrderStep.ReserveParts => await ReservePartsAsync(order, cancellationToken),
                WorkOrderStep.PerformWork => await PerformWorkAsync(order, cancellationToken),
                WorkOrderStep.QualityCheck => await QualityCheckAsync(order, cancellationToken),
                WorkOrderStep.Close => await CloseAsync(order, cancellationToken),
                _ => throw new ArgumentOutOfRangeException(nameof(step), step, null)
            };

            switch (outcome.Kind)
            {
                case StepOutcomeKind.Waiting:
                    return Progress(order, outcome.Note);
                case StepOutcomeKind.Failed:
                    return outcome.Error!;
            }

            order.MarkStep(step, StepState.Done, Services.Clock.UtcNow, outcome.Note);
        }

        return Progress(order, null);
    }

    // ---- Hooks: a subclass may change them, the defaults fit most work orders ----

    /// <summary>Hook: whether the work order has a diagnosis step (not for a tyre change or a planned service).</summary>
    protected virtual bool IncludesDiagnose => true;

    /// <summary>Hook: whether the quality check (maintenance inspection) is done.</summary>
    protected virtual bool IncludesQualityCheck => true;

    /// <summary>Hook: whether the work cannot start without parts.</summary>
    protected virtual bool RequiresParts => false;

    /// <summary>Hook: parts added automatically when none were entered (e.g. the plan task's standard parts).</summary>
    protected virtual Task<IReadOnlyList<WorkOrderPart>> StandardParts(WorkOrder order, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WorkOrderPart>>([]);

    /// <summary>Hook: extra work when the order is closed (e.g. record the service for the next due date).</summary>
    protected virtual Task OnClosingAsync(WorkOrder order, CancellationToken cancellationToken) => Task.CompletedTask;

    // ---- Steps (virtual: overridden only where a kind differs) ----

    /// <summary>The car goes to service through the MEDIATOR (Fleet InService, bookings reassigned, clients notified).</summary>
    protected virtual async Task<StepOutcome> OpenAsync(WorkOrder order, CancellationToken cancellationToken)
    {
        var now = Services.Clock.UtcNow;
        if (order.PlannedStart > now) return StepOutcome.Waiting($"Programată pentru {Services.Clock.ToLocal(order.PlannedStart):dd.MM.yyyy HH:mm}");

        var vehicle = await Services.Fleet.GetVehicleAsync(order.VehicleId, cancellationToken);
        if (vehicle is null) return StepOutcome.Failed(MaintenanceErrors.VehicleNotFound(order.VehicleId));
        if (vehicle.Status == "Rented") return StepOutcome.Waiting("Vehiculul este închiriat; lucrarea începe după returnare");

        var outcome = await Services.Mediator.VehicleEnteringServiceAsync(new ServiceEntry(
            order.VehicleId, order.PartnerId, HoldReason.WorkOrder, order.Id, $"{order.Number}: {order.Title}", now, order.PlannedEnd > now ? order.PlannedEnd : now.AddHours(1)),
            cancellationToken);

        order.Started(now, vehicle.Mileage, outcome.HoldId, outcome.Bookings.Select(b => new AffectedBooking(
            b.BookingId, b.PickupAt, b.Moved, b.NewVehicleDescription, b.FailureReason)));
        var moved = outcome.Bookings.Count(b => b.Moved);
        return StepOutcome.Done(outcome.Bookings.Count == 0 ? "Vehicul în service, nicio rezervare afectată" : $"Vehicul în service; {moved}/{outcome.Bookings.Count} rezervări reasignate");
    }

    protected virtual Task<StepOutcome> ScheduleWorkshopAsync(WorkOrder order, CancellationToken cancellationToken) =>
        Task.FromResult(order.IsAssigned
            ? StepOutcome.Done(order.IsExternal ? $"Atelier extern: {order.WorkshopName}" : "Atelier intern")
            : StepOutcome.Waiting("Alegeți atelierul (intern cu mecanic, sau extern)"));

    protected virtual Task<StepOutcome> DiagnoseAsync(WorkOrder order, CancellationToken cancellationToken) =>
        Task.FromResult(string.IsNullOrWhiteSpace(order.Diagnosis) ? StepOutcome.Waiting("Mecanicul completează diagnosticul") : StepOutcome.Done(order.Diagnosis));

    protected virtual async Task<StepOutcome> ReservePartsAsync(WorkOrder order, CancellationToken cancellationToken)
    {
        if (order.Parts.Count == 0)
        {
            order.AddStandardParts(await StandardParts(order, cancellationToken));
        }

        if (order.Parts.Count == 0 && RequiresParts) return StepOutcome.Waiting("Adăugați piesele necesare");

        order.ReserveAllParts();
        return StepOutcome.Done(order.Parts.Count == 0 ? "Fără piese" : $"{order.Parts.Count} piese rezervate ({order.PartsCost:0.00} {Services.Options.Currency})");
    }

    /// <summary>What "the work is done" means for this kind.</summary>
    protected abstract Task<StepOutcome> PerformWorkAsync(WorkOrder order, CancellationToken cancellationToken);

    /// <summary>A maintenance inspection (Inspections' MaintenanceInspectionCreator, through Shared) must be completed without findings.</summary>
    protected virtual async Task<StepOutcome> QualityCheckAsync(WorkOrder order, CancellationToken cancellationToken)
    {
        if (order.QualityInspectionId is not { } inspectionId)
        {
            var started = await Services.Inspections.StartAsync(order.VehicleId, $"Control de calitate {order.Number}: {order.Title}", cancellationToken);
            if (started.IsFailure) return StepOutcome.Failed(started.Error);
            order.QualityInspectionStarted(started.Value);
            return StepOutcome.Waiting($"Completați inspecția de control {started.Value}");
        }

        var inspection = await Services.Inspections.GetAsync(inspectionId, cancellationToken);
        if (inspection is null || !inspection.IsCompleted) return StepOutcome.Waiting($"Completați inspecția de control {inspectionId}");

        if (inspection.FailedItems.Count > 0)
        {
            order.QualityFailed(inspection.FailedItems);
            return StepOutcome.Failed(MaintenanceErrors.QualityCheckFailed(inspection.FailedItems));
        }

        order.QualityPassed(inspection.Mileage);
        return StepOutcome.Done($"Inspecția {inspectionId} fără neconformități");
    }

    /// <summary>Fixed: the hook, then the order is closed and the car comes back through the MEDIATOR.</summary>
    private async Task<StepOutcome> CloseAsync(WorkOrder order, CancellationToken cancellationToken)
    {
        await OnClosingAsync(order, cancellationToken);
        order.Closed(Services.Clock.UtcNow, Services.Options.Currency);
        var free = await Services.Mediator.VehicleLeavingServiceAsync(
            new ServiceExit(order.VehicleId, HoldReason.WorkOrder, order.Id, $"{order.Number} închisă"), cancellationToken);
        return StepOutcome.Done($"Cost total {order.TotalCost:0.00} {Services.Options.Currency}{(free ? "; vehicul disponibil" : "; vehiculul rămâne în service (alt motiv deschis)")}");
    }

    protected StepOutcome WorkReported(WorkOrder order) =>
        order.WorkReported ? StepOutcome.Done($"{order.LaborHours:0.##} h manoperă") : StepOutcome.Waiting("Mecanicul raportează manopera");

    private bool IsIncluded(WorkOrderStep step) => step switch
    {
        WorkOrderStep.Diagnose => IncludesDiagnose,
        WorkOrderStep.QualityCheck => IncludesQualityCheck,
        _ => true
    };

    private static WorkOrderProgress Progress(WorkOrder order, string? waitingFor) => new(order.CurrentStep, order.Status == WorkOrderStatus.Closed, waitingFor);
}

/// <summary>Planned service from a plan task: no diagnosis, the task's standard parts, recorded for the next due date.</summary>
public sealed class ScheduledServiceWorkOrder(WorkOrderProcessServices services, PlanService plans) : WorkOrderProcess(services)
{
    public override WorkOrderKind Kind => WorkOrderKind.ScheduledService;

    protected override bool IncludesDiagnose => false;

    protected override async Task<IReadOnlyList<WorkOrderPart>> StandardParts(WorkOrder order, CancellationToken cancellationToken) =>
        await plans.FindTaskAsync(order.VehicleId, order.PlanTaskCode, cancellationToken) is { } task
            ? task.Parts.Select(p => new WorkOrderPart(p.Name, p.PartNumber, p.Quantity, p.UnitPrice)).ToList()
            : [];

    protected override Task<StepOutcome> PerformWorkAsync(WorkOrder order, CancellationToken cancellationToken) => Task.FromResult(WorkReported(order));

    protected override Task OnClosingAsync(WorkOrder order, CancellationToken cancellationToken) => plans.RecordDoneAsync(order, cancellationToken);
}

/// <summary>Repair of a fault: diagnosis first, then the work.</summary>
public sealed class RepairWorkOrder(WorkOrderProcessServices services) : WorkOrderProcess(services)
{
    public override WorkOrderKind Kind => WorkOrderKind.Repair;

    protected override Task<StepOutcome> PerformWorkAsync(WorkOrder order, CancellationToken cancellationToken) =>
        Task.FromResult(order.WorkReported && string.IsNullOrWhiteSpace(order.WorkNotes)
            ? StepOutcome.Waiting("Descrieți reparația efectuată")
            : WorkReported(order));
}

/// <summary>Seasonal tyre change: no diagnosis; done in the company's own workshop unless one was chosen.</summary>
public sealed class TireChangeWorkOrder(WorkOrderProcessServices services, PlanService plans) : WorkOrderProcess(services)
{
    public override WorkOrderKind Kind => WorkOrderKind.TireChange;

    protected override bool IncludesDiagnose => false;

    protected override Task<StepOutcome> ScheduleWorkshopAsync(WorkOrder order, CancellationToken cancellationToken)
    {
        if (!order.IsAssigned)
        {
            order.AssignInternal(null, Services.Options.InternalHourlyRate);
        }

        return base.ScheduleWorkshopAsync(order, cancellationToken);
    }

    protected override Task<StepOutcome> PerformWorkAsync(WorkOrder order, CancellationToken cancellationToken) => Task.FromResult(WorkReported(order));

    protected override Task OnClosingAsync(WorkOrder order, CancellationToken cancellationToken) => plans.RecordDoneAsync(order, cancellationToken);
}

/// <summary>Repair of a damage from an approved damage case: the diagnosis comes from the case.</summary>
public sealed class DamageRepairWorkOrder(WorkOrderProcessServices services) : WorkOrderProcess(services)
{
    public override WorkOrderKind Kind => WorkOrderKind.DamageRepair;

    protected override Task<StepOutcome> DiagnoseAsync(WorkOrder order, CancellationToken cancellationToken)
    {
        if (order.Description is { } fromCase) order.PrefillDiagnosis($"Din cazul de daună: {fromCase}");
        return base.DiagnoseAsync(order, cancellationToken);
    }

    protected override Task<StepOutcome> PerformWorkAsync(WorkOrder order, CancellationToken cancellationToken) => Task.FromResult(WorkReported(order));
}

/// <summary>Picks the process of a work order's kind.</summary>
public sealed class WorkOrderProcessProvider(IEnumerable<WorkOrderProcess> processes)
{
    private readonly IReadOnlyDictionary<WorkOrderKind, WorkOrderProcess> _byKind = processes.ToDictionary(p => p.Kind);

    public WorkOrderProcess For(WorkOrderKind kind) =>
        _byKind.TryGetValue(kind, out var process) ? process : throw new InvalidOperationException($"No work order process registered for {kind}.");
}
