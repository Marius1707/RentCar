namespace RentCar.Modules.Maintenance.Domain;

public enum WorkOrderKind
{
    /// <summary>Planned service (revizie, ulei, distribuție …) from a maintenance plan.</summary>
    ScheduledService,

    Repair,

    /// <summary>Seasonal tyre change.</summary>
    TireChange,

    /// <summary>Repair of a damage found at an inspection (from an approved damage case).</summary>
    DamageRepair
}

public enum WorkOrderStatus
{
    Open,
    InProgress,
    Closed,
    Cancelled
}

/// <summary>The steps of every work order, in this fixed order (Template Method).</summary>
public enum WorkOrderStep
{
    Open,
    ScheduleWorkshop,
    Diagnose,
    ReserveParts,
    PerformWork,
    QualityCheck,
    Close
}

public enum StepState
{
    Done,

    /// <summary>Not part of this kind of work order (a hook said so).</summary>
    Skipped
}

public enum DueStatus
{
    Ok,

    /// <summary>Within 1000 km or 14 days (configurable).</summary>
    DueSoon,

    Overdue
}

public enum HoldReason
{
    WorkOrder,

    /// <summary>RCA or ITP expired: the vehicle cannot be rented until renewed.</summary>
    ExpiredDocuments
}

public enum AlertKind
{
    ServiceDue,
    DocumentExpiry
}
