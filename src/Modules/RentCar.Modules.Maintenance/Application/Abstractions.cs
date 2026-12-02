using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Maintenance.Application;

/// <summary>Bound from <c>Maintenance</c>.</summary>
public sealed class MaintenanceOptions
{
    public const string SectionName = "Maintenance";

    public string Currency { get; set; } = "MDL";

    /// <summary>Labour rate of the company's own workshop.</summary>
    public decimal InternalHourlyRate { get; set; } = 350m;

    public int DueSoonKm { get; set; } = 1000;

    public int DueSoonDays { get; set; } = 14;

    /// <summary>Document expiry alerts, in days before expiry (plus one when expired).</summary>
    public IReadOnlyList<int> DocumentAlertDays { get; set; } = [30, 7, 1];

    /// <summary>A vehicle with expired RCA / ITP is held this long for the booking reassignment (until renewed).</summary>
    public int ExpiredDocumentsHoldDays { get; set; } = 365;

    /// <summary>Maintenance cost above this share of the revenue: "consider selling".</summary>
    public decimal CostToRevenueWarningPercent { get; set; } = 60m;

    /// <summary>How often the alert job runs (it only sends what was not sent yet).</summary>
    public double AlertsIntervalHours { get; set; } = 24;

    public DueThresholds Thresholds => new(DueSoonKm, DueSoonDays);
}

/// <param name="MechanicId">Orders assigned to this mechanic (the company's own workshop).</param>
public sealed record WorkOrderFilter(Guid? PartnerId = null, Guid? VehicleId = null, WorkOrderStatus? Status = null, WorkOrderKind? Kind = null, Guid? MechanicId = null)
{
    /// <summary>The filter's conditions (shared by the EF repository and the in-memory one of the tests).</summary>
    public IQueryable<WorkOrder> Apply(IQueryable<WorkOrder> query)
    {
        if (PartnerId is { } partnerId) query = query.Where(o => o.PartnerId == partnerId);
        if (VehicleId is { } vehicleId) query = query.Where(o => o.VehicleId == vehicleId);
        if (Status is { } status) query = query.Where(o => o.Status == status);
        if (Kind is { } kind) query = query.Where(o => o.Kind == kind);
        if (MechanicId is { } mechanicId) query = query.Where(o => o.MechanicId == mechanicId);
        return query;
    }
}

public interface IMaintenanceRepository
{
    Task<WorkOrder?> GetWorkOrderAsync(Guid id, CancellationToken cancellationToken = default);

    Task<WorkOrder?> GetWorkOrderForDamageCaseAsync(Guid damageCaseId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WorkOrder>> ListWorkOrdersAsync(WorkOrderFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Closed work orders of the vehicle, closed in [from, to).</summary>
    Task<IReadOnlyList<WorkOrder>> ListClosedWorkOrdersAsync(Guid vehicleId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    void Add(WorkOrder workOrder);

    Task<MaintenancePlan?> GetPlanAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MaintenancePlan>> ListPlansAsync(Guid? partnerId, CancellationToken cancellationToken = default);

    void Add(MaintenancePlan plan);

    Task<IReadOnlyList<ServiceRecord>> ListServiceRecordsAsync(Guid vehicleId, CancellationToken cancellationToken = default);

    void Add(ServiceRecord record);

    Task<Workshop?> GetWorkshopAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Workshop>> ListWorkshopsAsync(Guid? partnerId, CancellationToken cancellationToken = default);

    void Add(Workshop workshop);

    /// <summary>Open holds, of one vehicle or of all of them.</summary>
    Task<IReadOnlyList<ServiceHold>> ListOpenHoldsAsync(Guid? vehicleId, CancellationToken cancellationToken = default);

    void Add(ServiceHold hold);

    Task<bool> AlertSentAsync(AlertKind kind, Guid vehicleId, string key, string level, CancellationToken cancellationToken = default);

    void Add(MaintenanceAlert alert);

    /// <summary>Commits. Unique-key and concurrency violations come back as Conflict failures.</summary>
    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}
