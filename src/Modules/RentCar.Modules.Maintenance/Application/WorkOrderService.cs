using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Maintenance.Application.Mediation;
using RentCar.Modules.Maintenance.Application.Processes;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Events;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Maintenance.Application;

/// <summary>Work orders: every change is followed by the process of its kind (Template Method), which goes as far as it can.</summary>
public sealed class WorkOrderService(
    IMaintenanceRepository repository,
    WorkOrderProcessProvider processes,
    IMaintenanceMediator mediator,
    PlanService plans,
    IFleetDirectory fleet,
    ICurrentUser currentUser,
    IClock clock,
    IOptions<MaintenanceOptions> options)
{
    public async Task<Result<(WorkOrder Order, WorkOrderProgress Progress)>> CreateAsync(CreateWorkOrderRequest request, CancellationToken cancellationToken = default)
    {
        var vehicle = await fleet.GetVehicleAsync(request.VehicleId, cancellationToken);
        if (vehicle is null) return MaintenanceErrors.VehicleNotFound(request.VehicleId);

        var task = await plans.FindTaskAsync(vehicle.VehicleId, request.PlanTaskCode, cancellationToken);
        if (request.PlanTaskCode is not null && task is null) return MaintenanceErrors.TaskNotInPlan(request.PlanTaskCode);

        var start = request.PlannedStart ?? clock.UtcNow;
        var hours = request.EstimatedHours ?? task?.EstimatedHours ?? 2m;
        var order = WorkOrder.Create(request.Kind, vehicle.PartnerId, vehicle.VehicleId, request.Title ?? task?.Name ?? request.Kind.ToString(), request.Description,
            start, request.PlannedEnd ?? start.AddHours((double)Math.Max(hours, 1m)), hours, currentUser.UserId, clock.UtcNow, task?.Code, request.DamageCaseId);
        repository.Add(order);

        var progress = await RunAsync(order, cancellationToken);
        return progress.IsFailure ? progress.Error : (order, progress.Value);
    }

    public Task<Result<(WorkOrder Order, WorkOrderProgress Progress)>> AssignAsync(Guid id, AssignmentRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, async order =>
        {
            if (request.WorkshopId is not { } workshopId)
            {
                return order.AssignInternal(request.MechanicId, request.HourlyRate ?? options.Value.InternalHourlyRate);
            }

            var workshop = await repository.GetWorkshopAsync(workshopId, cancellationToken);
            if (workshop is null || workshop.PartnerId != order.PartnerId) return MaintenanceErrors.WorkshopNotFound(workshopId);
            if (!workshop.IsActive) return MaintenanceErrors.WorkshopInactive;
            return order.AssignExternal(workshop.Id, workshop.Name, request.HourlyRate ?? workshop.HourlyRate);
        }, cancellationToken);

    public Task<Result<(WorkOrder Order, WorkOrderProgress Progress)>> DiagnoseAsync(Guid id, DiagnosisRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, order => Task.FromResult(order.SetDiagnosis(request.Diagnosis)), cancellationToken);

    public Task<Result<(WorkOrder Order, WorkOrderProgress Progress)>> AddPartAsync(Guid id, PartRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, order => Task.FromResult(order.AddPart(new WorkOrderPart(request.Name.Trim(), request.PartNumber, request.Quantity, request.UnitPrice))), cancellationToken);

    public Task<Result<(WorkOrder Order, WorkOrderProgress Progress)>> RemovePartAsync(Guid id, int index, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, order => Task.FromResult(order.RemovePart(index)), cancellationToken);

    public Task<Result<(WorkOrder Order, WorkOrderProgress Progress)>> ReportWorkAsync(Guid id, WorkReportRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, order => Task.FromResult(order.ReportWork(request.LaborHours, request.Notes)), cancellationToken);

    /// <summary>Runs the process again (e.g. after the quality-check inspection was completed in Inspections).</summary>
    public Task<Result<(WorkOrder Order, WorkOrderProgress Progress)>> AdvanceAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, _ => Task.FromResult(Result.Success()), cancellationToken);

    /// <summary>Cancels the order; if it had taken the car out of service, the car comes back (through the mediator).</summary>
    public async Task<Result<WorkOrder>> CancelAsync(Guid id, CancelRequest request, CancellationToken cancellationToken = default)
    {
        var order = await repository.GetWorkOrderAsync(id, cancellationToken);
        if (order is null) return MaintenanceErrors.WorkOrderNotFound(id);

        var cancelled = order.Cancel(request.Reason, clock.UtcNow);
        if (cancelled.IsFailure) return cancelled.Error;

        if (order.HoldId is not null)
        {
            await mediator.VehicleLeavingServiceAsync(new ServiceExit(order.VehicleId, HoldReason.WorkOrder, order.Id, $"{order.Number} anulată"), cancellationToken);
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : order;
    }

    /// <summary>Runs the template method and saves — also when a step failed (a failed quality check reopens the work).</summary>
    internal async Task<Result<WorkOrderProgress>> RunAsync(WorkOrder order, CancellationToken cancellationToken)
    {
        var progress = await processes.For(order.Kind).ExecuteAsync(order, cancellationToken);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;
        return progress;
    }

    private async Task<Result<(WorkOrder Order, WorkOrderProgress Progress)>> ChangeAsync(Guid id, Func<WorkOrder, Task<Result>> change, CancellationToken cancellationToken)
    {
        var order = await repository.GetWorkOrderAsync(id, cancellationToken);
        if (order is null) return MaintenanceErrors.WorkOrderNotFound(id);

        var changed = await change(order);
        if (changed.IsFailure) return changed.Error;

        var progress = await RunAsync(order, cancellationToken);
        return progress.IsFailure ? progress.Error : (order, progress.Value);
    }
}

/// <summary>
/// The car is back (return inspection, or the booking closed): work orders that were waiting at Open because the
/// vehicle was rented go on now. Idempotent: an order already past Open is left alone.
/// </summary>
public sealed class VehicleReturnedHandler(
    IMaintenanceRepository repository,
    WorkOrderService workOrders,
    ILogger<VehicleReturnedHandler> logger) :
    IDomainEventHandler<VehicleInspectedIntegrationEvent>,
    IDomainEventHandler<BookingRentalCompletedIntegrationEvent>
{
    public Task HandleAsync(VehicleInspectedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        e.Kind == InspectionKind.Return ? ResumeAsync(e.VehicleId, cancellationToken) : Task.CompletedTask;

    public Task HandleAsync(BookingRentalCompletedIntegrationEvent e, CancellationToken cancellationToken = default) => ResumeAsync(e.VehicleId, cancellationToken);

    private async Task ResumeAsync(Guid vehicleId, CancellationToken cancellationToken)
    {
        var waiting = (await repository.ListWorkOrdersAsync(new WorkOrderFilter(VehicleId: vehicleId, Status: WorkOrderStatus.Open), cancellationToken))
            .Where(o => !o.HasPassed(WorkOrderStep.Open))
            .ToList();

        foreach (var order in waiting)
        {
            var progress = await workOrders.RunAsync(order, cancellationToken);
            logger.LogInformation("Vehicle {VehicleId} back: work order {Number} → {Step} ({Waiting})", vehicleId, order.Number,
                progress.IsSuccess ? progress.Value.CurrentStep : order.CurrentStep, progress.IsSuccess ? progress.Value.WaitingFor : progress.Error.Message);
        }
    }
}

/// <summary>Inspections → Maintenance: an approved damage case becomes a damage-repair work order (idempotent per case).</summary>
public sealed class DamageCaseApprovedHandler(
    IMaintenanceRepository repository,
    WorkOrderService workOrders,
    ILogger<DamageCaseApprovedHandler> logger) : IDomainEventHandler<DamageCaseApprovedIntegrationEvent>
{
    public async Task HandleAsync(DamageCaseApprovedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        if (await repository.GetWorkOrderForDamageCaseAsync(e.DamageCaseId, cancellationToken) is not null) return; // delivered again

        var created = await workOrders.CreateAsync(new CreateWorkOrderRequest(
            WorkOrderKind.DamageRepair, e.VehicleId, $"Reparație daună (gravitate {e.Severity}/5)", e.Description,
            PlannedStart: null, PlannedEnd: null, EstimatedHours: null, PlanTaskCode: null, DamageCaseId: e.DamageCaseId), cancellationToken);

        if (created.IsFailure)
        {
            if (created.Error.Code == "Maintenance.VehicleNotFound")
            {
                logger.LogWarning("Damage case {CaseId}: vehicle {VehicleId} not found, no work order", e.DamageCaseId, e.VehicleId);
                return;
            }

            throw new InvalidOperationException($"Damage repair work order for case {e.DamageCaseId} not created: {created.Error.Message}"); // the outbox retries
        }

        logger.LogInformation("Damage case {CaseId} → work order {Number} ({Waiting})", e.DamageCaseId, created.Value.Order.Number, created.Value.Progress.WaitingFor);
    }
}
