using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Maintenance.Domain;

public sealed record StandardPart(string Name, string? PartNumber, decimal Quantity, decimal UnitPrice);

/// <summary>A recurring job: every <see cref="IntervalKm"/> km OR every <see cref="IntervalMonths"/> months, whichever comes first.</summary>
public sealed record PlanTask(
    string Code,
    string Name,
    WorkOrderKind Kind,
    int? IntervalKm,
    int? IntervalMonths,
    decimal EstimatedHours,
    IReadOnlyList<StandardPart> Parts);

/// <summary>
/// Maintenance plan of a company (spec §8), for one vehicle, a make/model, a class, or the whole fleet. For a vehicle,
/// the most specific plan that has a task wins (vehicle &gt; model &gt; class &gt; company).
/// </summary>
public sealed class MaintenancePlan : AggregateRoot
{
    private MaintenancePlan()
    {
        // EF Core
    }

    private MaintenancePlan(Guid partnerId)
    {
        PartnerId = partnerId;
    }

    public Guid PartnerId { get; private set; }

    public string Name { get; private set; } = null!;

    public Guid? VehicleId { get; private set; }

    public string? Make { get; private set; }

    public string? Model { get; private set; }

    public VehicleClass? VehicleClass { get; private set; }

    public IReadOnlyList<PlanTask> Tasks { get; private set; } = [];

    public bool IsActive { get; private set; } = true;

    /// <summary>The date the plan starts counting from when a vehicle has no service record yet.</summary>
    public DateOnly StartsOn { get; private set; }

    /// <summary>3 = one vehicle, 2 = make/model, 1 = class, 0 = the whole fleet.</summary>
    public int Specificity => VehicleId is not null ? 3 : Model is not null ? 2 : VehicleClass is not null ? 1 : 0;

    public static Result<MaintenancePlan> Create(Guid partnerId, string name, Guid? vehicleId, string? make, string? model, VehicleClass? vehicleClass,
        IReadOnlyList<PlanTask> tasks, DateOnly startsOn)
    {
        var plan = new MaintenancePlan(partnerId);
        var updated = plan.Update(name, vehicleId, make, model, vehicleClass, tasks, startsOn, isActive: true);
        return updated.IsFailure ? updated.Error : plan;
    }

    public Result Update(string name, Guid? vehicleId, string? make, string? model, VehicleClass? vehicleClass, IReadOnlyList<PlanTask> tasks, DateOnly startsOn, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(name)) return MaintenanceErrors.InvalidPlan("The plan needs a name.");
        if (tasks.Count == 0) return MaintenanceErrors.InvalidPlan("The plan needs at least one task.");
        if (model is not null && make is null) return MaintenanceErrors.InvalidPlan("A model plan needs the make too.");
        if (tasks.Select(t => t.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != tasks.Count) return MaintenanceErrors.InvalidPlan("Task codes must be unique.");

        foreach (var task in tasks)
        {
            if (task.IntervalKm is null && task.IntervalMonths is null) return MaintenanceErrors.InvalidPlan($"Task {task.Code} needs a km or a month interval.");
            if (task.IntervalKm <= 0 || task.IntervalMonths <= 0) return MaintenanceErrors.InvalidPlan($"Task {task.Code}: intervals must be positive.");
            if (task.Kind is WorkOrderKind.Repair or WorkOrderKind.DamageRepair) return MaintenanceErrors.InvalidPlan($"Task {task.Code}: only planned services and tyre changes are scheduled.");
        }

        Name = name.Trim();
        VehicleId = vehicleId;
        Make = string.IsNullOrWhiteSpace(make) ? null : make.Trim();
        Model = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        VehicleClass = vehicleClass;
        Tasks = tasks.Select(t => t with { Code = t.Code.Trim().ToUpperInvariant() }).ToList();
        StartsOn = startsOn;
        IsActive = isActive;
        return Result.Success();
    }

    public void Deactivate() => IsActive = false;

    public bool AppliesTo(FleetVehicleInfo vehicle) =>
        IsActive && vehicle.PartnerId == PartnerId &&
        (VehicleId is null || VehicleId == vehicle.VehicleId) &&
        (Make is null || string.Equals(Make, vehicle.Make, StringComparison.OrdinalIgnoreCase)) &&
        (Model is null || string.Equals(Model, vehicle.Model, StringComparison.OrdinalIgnoreCase)) &&
        (VehicleClass is null || VehicleClass == vehicle.Class);
}

/// <summary>When a planned task was last done on a vehicle (by a closed work order, or recorded by hand as the starting point).</summary>
public sealed class ServiceRecord : BaseEntity
{
    private ServiceRecord()
    {
        // EF Core
    }

    public ServiceRecord(Guid partnerId, Guid vehicleId, string taskCode, DateOnly doneOn, int mileage, Guid? workOrderId, string? note)
    {
        PartnerId = partnerId;
        VehicleId = vehicleId;
        TaskCode = taskCode.Trim().ToUpperInvariant();
        DoneOn = doneOn;
        Mileage = mileage;
        WorkOrderId = workOrderId;
        Note = note;
    }

    public Guid PartnerId { get; private set; }

    public Guid VehicleId { get; private set; }

    public string TaskCode { get; private set; } = null!;

    public DateOnly DoneOn { get; private set; }

    public int Mileage { get; private set; }

    public Guid? WorkOrderId { get; private set; }

    public string? Note { get; private set; }
}

/// <summary>When a task becomes due: km and date, which one comes first.</summary>
/// <param name="TriggeredBy">"Km", "Time" or "Km+Time" when due / overdue; null when OK.</param>
public sealed record ServiceDue(
    Guid VehicleId,
    string TaskCode,
    string TaskName,
    WorkOrderKind Kind,
    int LastMileage,
    DateOnly LastDoneOn,
    int? DueAtKm,
    DateOnly? DueOn,
    int? KmLeft,
    int? DaysLeft,
    DueStatus Status,
    string? TriggeredBy);

public sealed record DueThresholds(int SoonKm = 1000, int SoonDays = 14);

/// <summary>"At X km OR at Y months, whichever comes first", from the last time the task was done.</summary>
public static class DueCalculator
{
    public static ServiceDue Compute(Guid vehicleId, PlanTask task, int lastMileage, DateOnly lastDoneOn, int currentMileage, DateOnly today, DueThresholds thresholds)
    {
        int? dueAtKm = task.IntervalKm is { } km ? lastMileage + km : null;
        DateOnly? dueOn = task.IntervalMonths is { } months ? lastDoneOn.AddMonths(months) : null;
        int? kmLeft = dueAtKm - currentMileage;
        int? daysLeft = dueOn is { } d ? d.DayNumber - today.DayNumber : null;

        var kmOverdue = kmLeft <= 0;
        var timeOverdue = daysLeft <= 0;
        var kmSoon = kmLeft <= thresholds.SoonKm;
        var timeSoon = daysLeft <= thresholds.SoonDays;

        var (status, byKm, byTime) = kmOverdue || timeOverdue
            ? (DueStatus.Overdue, kmOverdue, timeOverdue)
            : kmSoon || timeSoon
                ? (DueStatus.DueSoon, kmSoon, timeSoon)
                : (DueStatus.Ok, false, false);

        var triggeredBy = (byKm, byTime) switch
        {
            (true, true) => "Km+Time",
            (true, false) => "Km",
            (false, true) => "Time",
            _ => null
        };

        return new ServiceDue(vehicleId, task.Code, task.Name, task.Kind, lastMileage, lastDoneOn, dueAtKm, dueOn, kmLeft, daysLeft, status, triggeredBy);
    }
}
