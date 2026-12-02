using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Maintenance.Domain;

public sealed record WorkOrderPart(string Name, string? PartNumber, decimal Quantity, decimal UnitPrice, bool Reserved = false)
{
    public decimal Total => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
}

public sealed record StepEntry(WorkOrderStep Step, StepState State, DateTime At, string? Note);

/// <summary>A booking that held the vehicle when it went to service, and what happened to it.</summary>
public sealed record AffectedBooking(Guid BookingId, DateTime PickupAt, bool Moved, string? NewVehicle, string? Reason);

/// <summary>
/// Work order (spec §8): kind, vehicle, company, internal or external workshop, mechanic, parts (quantity × price),
/// labour (hours × rate), total cost, estimated and actual duration. Its steps are driven by the
/// <see cref="Application.Processes.WorkOrderProcess"/> of its kind (Template Method); this class only records them.
/// </summary>
public sealed class WorkOrder : AggregateRoot
{
    private WorkOrder()
    {
        // EF Core
    }

    private WorkOrder(WorkOrderKind kind, Guid partnerId, Guid vehicleId, string title, string? description, DateTime plannedStart, DateTime plannedEnd,
        decimal estimatedHours, Guid? createdBy, DateTime utcNow)
    {
        Kind = kind;
        PartnerId = partnerId;
        VehicleId = vehicleId;
        Title = title;
        Description = description;
        PlannedStart = plannedStart;
        PlannedEnd = plannedEnd;
        EstimatedHours = estimatedHours;
        CreatedBy = createdBy;
        CreatedAtUtc = utcNow;
        Status = WorkOrderStatus.Open;
        Number = $"WO-{utcNow:yyyy}-{Id.ToString("N")[^6..].ToUpperInvariant()}";
    }

    public string Number { get; private set; } = null!;

    public WorkOrderKind Kind { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid VehicleId { get; private set; }

    public string Title { get; private set; } = null!;

    public string? Description { get; private set; }

    public WorkOrderStatus Status { get; private set; }

    /// <summary>Plan task this order performs (scheduled service / tyre change).</summary>
    public string? PlanTaskCode { get; private set; }

    /// <summary>Damage case it repairs (damage repair).</summary>
    public Guid? DamageCaseId { get; private set; }

    // ---- Workshop ----

    public bool IsExternal => WorkshopId is not null;

    public Guid? WorkshopId { get; private set; }

    public string? WorkshopName { get; private set; }

    public Guid? MechanicId { get; private set; }

    public bool IsAssigned { get; private set; }

    public decimal HourlyRate { get; private set; }

    // ---- Work ----

    public string? Diagnosis { get; private set; }

    public IReadOnlyList<WorkOrderPart> Parts { get; private set; } = [];

    public decimal LaborHours { get; private set; }

    public string? WorkNotes { get; private set; }

    public bool WorkReported { get; private set; }

    public Guid? QualityInspectionId { get; private set; }

    public IReadOnlyList<string> QualityFindings { get; private set; } = [];

    public int? MileageAtService { get; private set; }

    public IReadOnlyList<AffectedBooking> AffectedBookings { get; private set; } = [];

    public Guid? HoldId { get; private set; }

    // ---- Time ----

    public DateTime CreatedAtUtc { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public DateTime PlannedStart { get; private set; }

    public DateTime PlannedEnd { get; private set; }

    public decimal EstimatedHours { get; private set; }

    public DateTime? StartedAt { get; private set; }

    public DateTime? ClosedAt { get; private set; }

    public string? CancelReason { get; private set; }

    public IReadOnlyList<StepEntry> Steps { get; private set; } = [];

    // ---- Derived ----

    public decimal PartsCost => Parts.Sum(p => p.Total);

    public decimal LaborCost => Math.Round(LaborHours * HourlyRate, 2, MidpointRounding.AwayFromZero);

    public decimal TotalCost => PartsCost + LaborCost;

    public TimeSpan EstimatedDuration => PlannedEnd - PlannedStart;

    public TimeSpan? ActualDuration => StartedAt is { } start && ClosedAt is { } end ? end - start : null;

    /// <summary>The first step not done or skipped yet (Close when everything else is done).</summary>
    public WorkOrderStep CurrentStep => Enum.GetValues<WorkOrderStep>().FirstOrDefault(s => !HasPassed(s), WorkOrderStep.Close);

    public bool IsFinished => Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled;

    public static WorkOrder Create(WorkOrderKind kind, Guid partnerId, Guid vehicleId, string title, string? description,
        DateTime plannedStart, DateTime plannedEnd, decimal estimatedHours, Guid? createdBy, DateTime utcNow, string? planTaskCode = null, Guid? damageCaseId = null) =>
        new(kind, partnerId, vehicleId, title.Trim(), description?.Trim(), plannedStart, plannedEnd < plannedStart ? plannedStart : plannedEnd, estimatedHours, createdBy, utcNow)
        {
            PlanTaskCode = planTaskCode?.Trim().ToUpperInvariant(),
            DamageCaseId = damageCaseId
        };

    public bool HasPassed(WorkOrderStep step) => Steps.Any(s => s.Step == step);

    // ---- Input from the mechanic / operator (only while the step is open) ----

    public Result AssignInternal(Guid? mechanicId, decimal hourlyRate) =>
        Change(WorkOrderStep.ScheduleWorkshop, () =>
        {
            WorkshopId = null;
            WorkshopName = null;
            MechanicId = mechanicId;
            HourlyRate = hourlyRate;
            IsAssigned = true;
        });

    public Result AssignExternal(Guid workshopId, string workshopName, decimal hourlyRate) =>
        Change(WorkOrderStep.ScheduleWorkshop, () =>
        {
            WorkshopId = workshopId;
            WorkshopName = workshopName;
            MechanicId = null;
            HourlyRate = hourlyRate;
            IsAssigned = true;
        });

    public Result SetDiagnosis(string diagnosis) => Change(WorkOrderStep.Diagnose, () => Diagnosis = diagnosis.Trim());

    public Result AddPart(WorkOrderPart part)
    {
        if (part.Quantity <= 0) return MaintenanceErrors.InvalidAmount("The quantity");
        if (part.UnitPrice < 0) return MaintenanceErrors.InvalidAmount("The price");
        return Change(WorkOrderStep.PerformWork, () => Parts = [.. Parts, part with { Reserved = HasPassed(WorkOrderStep.ReserveParts) }]);
    }

    public Result RemovePart(int index)
    {
        if (index < 0 || index >= Parts.Count) return MaintenanceErrors.PartNotFound(index);
        return Change(WorkOrderStep.PerformWork, () => Parts = Parts.Where((_, i) => i != index).ToList());
    }

    public Result ReportWork(decimal laborHours, string? notes)
    {
        if (laborHours <= 0) return MaintenanceErrors.InvalidAmount("The labour hours");
        return Change(WorkOrderStep.PerformWork, () =>
        {
            LaborHours = laborHours;
            WorkNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            WorkReported = true;
        });
    }

    // ---- Recorded by the process ----

    internal void Started(DateTime utcNow, int mileage, Guid holdId, IEnumerable<AffectedBooking> bookings)
    {
        StartedAt = utcNow;
        MileageAtService = mileage;
        HoldId = holdId;
        AffectedBookings = bookings.ToList();
        Status = WorkOrderStatus.InProgress;
    }

    internal void MarkStep(WorkOrderStep step, StepState state, DateTime utcNow, string? note) =>
        Steps = [.. Steps.Where(s => s.Step != step), new StepEntry(step, state, utcNow, note)];

    internal void AddStandardParts(IEnumerable<WorkOrderPart> parts) => Parts = [.. Parts, .. parts];

    internal void ReserveAllParts() => Parts = Parts.Select(p => p with { Reserved = true }).ToList();

    internal void PrefillDiagnosis(string diagnosis) => Diagnosis ??= diagnosis;

    internal void QualityInspectionStarted(Guid inspectionId) => QualityInspectionId = inspectionId;

    internal void QualityPassed(int? mileage)
    {
        QualityFindings = [];
        if (mileage is { } km) MileageAtService = Math.Max(MileageAtService ?? 0, km);
    }

    /// <summary>The quality check failed: the work step is reopened (and a new check will be made).</summary>
    internal void QualityFailed(IReadOnlyList<string> findings)
    {
        QualityFindings = findings;
        QualityInspectionId = null;
        WorkReported = false;
        Steps = Steps.Where(s => s.Step != WorkOrderStep.PerformWork).ToList();
    }

    internal void Closed(DateTime utcNow, string currency)
    {
        (ClosedAt, Status) = (utcNow, WorkOrderStatus.Closed);
        Raise(new WorkOrderClosedIntegrationEvent(Id, Number, PartnerId, VehicleId, Kind.ToString(), Title, TotalCost, currency, utcNow));
    }

    public Result Cancel(string reason, DateTime utcNow)
    {
        if (IsFinished) return MaintenanceErrors.NotEditable(Status);
        CancelReason = reason.Trim();
        ClosedAt = utcNow;
        Status = WorkOrderStatus.Cancelled;
        return Result.Success();
    }

    private Result Change(WorkOrderStep untilStep, Action apply)
    {
        if (IsFinished) return MaintenanceErrors.NotEditable(Status);
        if (HasPassed(untilStep)) return MaintenanceErrors.StepAlreadyDone(untilStep);
        apply();
        return Result.Success();
    }
}

/// <summary>External workshop (service auto partener): contacts and rates.</summary>
public sealed class Workshop : AggregateRoot
{
    private Workshop()
    {
        // EF Core
    }

    private Workshop(Guid partnerId)
    {
        PartnerId = partnerId;
    }

    public Guid PartnerId { get; private set; }

    public string Name { get; private set; } = null!;

    public string? ContactPerson { get; private set; }

    public string? Phone { get; private set; }

    public string? Email { get; private set; }

    public string? Address { get; private set; }

    public decimal HourlyRate { get; private set; }

    public string? Specialties { get; private set; }

    public bool IsActive { get; private set; }

    public static Workshop Create(Guid partnerId) => new(partnerId);

    public void Update(string name, string? contactPerson, string? phone, string? email, string? address, decimal hourlyRate, string? specialties, bool isActive)
    {
        Name = name.Trim();
        ContactPerson = contactPerson;
        Phone = phone;
        Email = email;
        Address = address;
        HourlyRate = hourlyRate;
        Specialties = specialties;
        IsActive = isActive;
    }
}

/// <summary>
/// A reason to keep a vehicle out of service (a work order, or expired RCA / ITP). The first open hold of a vehicle
/// sends it to InService (Fleet, through the outbox); releasing the last one brings it back to Available.
/// </summary>
public sealed class ServiceHold : AggregateRoot
{
    private ServiceHold()
    {
        // EF Core
    }

    private ServiceHold(Guid vehicleId, Guid partnerId, HoldReason reason, Guid? workOrderId, string description, DateTime from, DateTime until)
    {
        VehicleId = vehicleId;
        PartnerId = partnerId;
        Reason = reason;
        WorkOrderId = workOrderId;
        Description = description;
        From = from;
        Until = until;
    }

    public Guid VehicleId { get; private set; }

    public Guid PartnerId { get; private set; }

    public HoldReason Reason { get; private set; }

    public Guid? WorkOrderId { get; private set; }

    public string Description { get; private set; } = null!;

    public DateTime From { get; private set; }

    public DateTime Until { get; private set; }

    public DateTime? ReleasedAt { get; private set; }

    public bool IsOpen => ReleasedAt is null;

    /// <param name="vehicleAlreadyHeld">Another open hold already keeps the vehicle in service: no event.</param>
    public static ServiceHold Start(Guid vehicleId, Guid partnerId, HoldReason reason, Guid? workOrderId, string description, DateTime from, DateTime until, bool vehicleAlreadyHeld)
    {
        var hold = new ServiceHold(vehicleId, partnerId, reason, workOrderId, description, from, until);
        if (!vehicleAlreadyHeld)
        {
            hold.Raise(new VehicleServiceStartedIntegrationEvent(vehicleId, hold.Id, description, from));
        }

        return hold;
    }

    /// <param name="lastOpenHold">No other open hold remains: the vehicle goes back to Available.</param>
    public void Release(DateTime utcNow, string note, bool lastOpenHold)
    {
        if (!IsOpen) return;
        ReleasedAt = utcNow;
        if (lastOpenHold)
        {
            Raise(new VehicleServiceEndedIntegrationEvent(VehicleId, Id, note, utcNow));
        }
    }
}

/// <summary>
/// An alert already raised (each level of each due date / document expiry once). Raising it publishes the event the
/// Notifications observers turn into messages for the admins, the company and its mechanics.
/// </summary>
public sealed class MaintenanceAlert : AggregateRoot
{
    private MaintenanceAlert()
    {
        // EF Core
    }

    public MaintenanceAlert(AlertKind kind, Guid partnerId, Guid vehicleId, string key, string level, string message, bool isCritical,
        IReadOnlyDictionary<string, string> data, DateTime sentAt)
    {
        Kind = kind;
        PartnerId = partnerId;
        VehicleId = vehicleId;
        Key = key;
        Level = level;
        Message = message;
        SentAt = sentAt;
        Raise(new MaintenanceAlertIntegrationEvent(Id, kind.ToString(), partnerId, vehicleId, level, isCritical, data, sentAt));
    }

    public AlertKind Kind { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid VehicleId { get; private set; }

    /// <summary>E.g. "OIL:30000:2027-05-01" or "RCA:2026-12-24".</summary>
    public string Key { get; private set; } = null!;

    /// <summary>DueSoon / Overdue, or 30 / 7 / 1 / expired days.</summary>
    public string Level { get; private set; } = null!;

    public string Message { get; private set; } = null!;

    /// <summary>Kept for the existing column; the recipients are decided by Notifications.</summary>
    public int Recipients { get; private set; }

    public DateTime SentAt { get; private set; }
}
