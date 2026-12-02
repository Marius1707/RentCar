using Microsoft.Extensions.Options;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Maintenance.Application;

/// <summary>Maintenance plans and due dates ("at X km OR Y months, whichever comes first").</summary>
public sealed class PlanService(IMaintenanceRepository repository, IFleetDirectory fleet, IClock clock, IOptions<MaintenanceOptions> options)
{
    public async Task<Result<MaintenancePlan>> CreateAsync(Guid partnerId, PlanRequest request, CancellationToken cancellationToken = default)
    {
        var created = MaintenancePlan.Create(partnerId, request.Name, request.VehicleId, request.Make, request.Model, request.VehicleClass,
            request.Tasks.Select(ToTask).ToList(), request.StartsOn ?? clock.Today);
        if (created.IsFailure) return created.Error;

        repository.Add(created.Value);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : created.Value;
    }

    public async Task<Result<MaintenancePlan>> UpdateAsync(Guid planId, PlanRequest request, CancellationToken cancellationToken = default)
    {
        var plan = await repository.GetPlanAsync(planId, cancellationToken);
        if (plan is null) return MaintenanceErrors.PlanNotFound(planId);

        var updated = plan.Update(request.Name, request.VehicleId, request.Make, request.Model, request.VehicleClass,
            request.Tasks.Select(ToTask).ToList(), request.StartsOn ?? plan.StartsOn, request.IsActive);
        if (updated.IsFailure) return updated.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : plan;
    }

    /// <summary>For each task code, the task of the most specific active plan of the vehicle (vehicle &gt; model &gt; class &gt; fleet).</summary>
    public async Task<IReadOnlyList<(MaintenancePlan Plan, PlanTask Task)>> TasksForAsync(FleetVehicleInfo vehicle, CancellationToken cancellationToken = default)
    {
        var plans = (await repository.ListPlansAsync(vehicle.PartnerId, cancellationToken)).Where(p => p.AppliesTo(vehicle)).OrderByDescending(p => p.Specificity);
        return plans
            .SelectMany(p => p.Tasks.Select(t => (Plan: p, Task: t)))
            .GroupBy(x => x.Task.Code)
            .Select(g => g.First())
            .ToList();
    }

    public async Task<PlanTask?> FindTaskAsync(Guid vehicleId, string? taskCode, CancellationToken cancellationToken = default)
    {
        if (taskCode is null) return null;
        var vehicle = await fleet.GetVehicleAsync(vehicleId, cancellationToken);
        return vehicle is null ? null : (await TasksForAsync(vehicle, cancellationToken)).Select(x => x.Task).FirstOrDefault(t => t.Code == taskCode);
    }

    public async Task<Result<IReadOnlyList<ServiceDue>>> GetDuesAsync(Guid vehicleId, CancellationToken cancellationToken = default)
    {
        var vehicle = await fleet.GetVehicleAsync(vehicleId, cancellationToken);
        if (vehicle is null) return MaintenanceErrors.VehicleNotFound(vehicleId);
        return Result.Success(await ComputeDuesAsync(vehicle, cancellationToken));
    }

    /// <summary>Due date of every task of the vehicle, from its last service record (or the plan start, at 0 km) and its current mileage.</summary>
    public async Task<IReadOnlyList<ServiceDue>> ComputeDuesAsync(FleetVehicleInfo vehicle, CancellationToken cancellationToken = default)
    {
        var records = await repository.ListServiceRecordsAsync(vehicle.VehicleId, cancellationToken);
        var today = clock.Today;

        return (await TasksForAsync(vehicle, cancellationToken))
            .Select(x =>
            {
                var last = records.Where(r => r.TaskCode == x.Task.Code).OrderByDescending(r => r.DoneOn).ThenByDescending(r => r.Mileage).FirstOrDefault();
                return DueCalculator.Compute(vehicle.VehicleId, x.Task, last?.Mileage ?? 0, last?.DoneOn ?? x.Plan.StartsOn, vehicle.Mileage, today, options.Value.Thresholds);
            })
            .OrderBy(d => d.Status == DueStatus.Overdue ? 0 : d.Status == DueStatus.DueSoon ? 1 : 2)
            .ThenBy(d => d.KmLeft ?? int.MaxValue)
            .ToList();
    }

    /// <summary>Records a service done outside the system (the starting point of the next due date).</summary>
    public async Task<Result<ServiceRecord>> RecordAsync(Guid vehicleId, ServiceRecordRequest request, CancellationToken cancellationToken = default)
    {
        var vehicle = await fleet.GetVehicleAsync(vehicleId, cancellationToken);
        if (vehicle is null) return MaintenanceErrors.VehicleNotFound(vehicleId);

        var code = request.TaskCode.Trim().ToUpperInvariant();
        if ((await TasksForAsync(vehicle, cancellationToken)).All(x => x.Task.Code != code)) return MaintenanceErrors.TaskNotInPlan(code);

        var record = new ServiceRecord(vehicle.PartnerId, vehicleId, code, request.DoneOn, request.Mileage, null, request.Note);
        repository.Add(record);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : record;
    }

    /// <summary>A closed planned work order is the new starting point of its task.</summary>
    public async Task RecordDoneAsync(WorkOrder order, CancellationToken cancellationToken)
    {
        if (order.PlanTaskCode is null) return;
        var mileage = order.MileageAtService ?? (await fleet.GetVehicleAsync(order.VehicleId, cancellationToken))?.Mileage ?? 0;
        repository.Add(new ServiceRecord(order.PartnerId, order.VehicleId, order.PlanTaskCode, clock.Today, mileage, order.Id, order.Number));
    }

    private static PlanTask ToTask(PlanTaskRequest t) =>
        new(t.Code, t.Name, t.Kind, t.IntervalKm, t.IntervalMonths, t.EstimatedHours,
            (t.Parts ?? []).Select(p => new StandardPart(p.Name, p.PartNumber, p.Quantity, p.UnitPrice)).ToList());
}
