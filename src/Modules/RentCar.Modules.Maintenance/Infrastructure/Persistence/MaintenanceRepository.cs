using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Maintenance.Application;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Maintenance.Infrastructure.Persistence;

internal sealed class MaintenanceRepository(MaintenanceDbContext db) : IMaintenanceRepository
{
    public Task<WorkOrder?> GetWorkOrderAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.WorkOrders.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public Task<WorkOrder?> GetWorkOrderForDamageCaseAsync(Guid damageCaseId, CancellationToken cancellationToken = default) =>
        db.WorkOrders.FirstOrDefaultAsync(o => o.DamageCaseId == damageCaseId, cancellationToken);

    public async Task<IReadOnlyList<WorkOrder>> ListWorkOrdersAsync(WorkOrderFilter filter, CancellationToken cancellationToken = default)
    {
        var query = db.WorkOrders.AsQueryable();
        if (filter.PartnerId is { } partnerId) query = query.Where(o => o.PartnerId == partnerId);
        if (filter.VehicleId is { } vehicleId) query = query.Where(o => o.VehicleId == vehicleId);
        if (filter.Status is { } status) query = query.Where(o => o.Status == status);
        if (filter.Kind is { } kind) query = query.Where(o => o.Kind == kind);
        return await query.OrderByDescending(o => o.CreatedAtUtc).Take(200).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<WorkOrder>> ListClosedWorkOrdersAsync(Guid vehicleId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default) =>
        await db.WorkOrders
            .Where(o => o.VehicleId == vehicleId && o.Status == WorkOrderStatus.Closed && o.ClosedAt >= fromUtc && o.ClosedAt < toUtc)
            .ToListAsync(cancellationToken);

    public void Add(WorkOrder workOrder) => db.WorkOrders.Add(workOrder);

    public Task<MaintenancePlan?> GetPlanAsync(Guid id, CancellationToken cancellationToken = default) => db.Plans.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<MaintenancePlan>> ListPlansAsync(Guid? partnerId, CancellationToken cancellationToken = default) =>
        await db.Plans.Where(p => partnerId == null || p.PartnerId == partnerId).OrderBy(p => p.Name).ToListAsync(cancellationToken);

    public void Add(MaintenancePlan plan) => db.Plans.Add(plan);

    public async Task<IReadOnlyList<ServiceRecord>> ListServiceRecordsAsync(Guid vehicleId, CancellationToken cancellationToken = default) =>
        await db.ServiceRecords.Where(r => r.VehicleId == vehicleId).ToListAsync(cancellationToken);

    public void Add(ServiceRecord record) => db.ServiceRecords.Add(record);

    public Task<Workshop?> GetWorkshopAsync(Guid id, CancellationToken cancellationToken = default) => db.Workshops.FirstOrDefaultAsync(w => w.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Workshop>> ListWorkshopsAsync(Guid? partnerId, CancellationToken cancellationToken = default) =>
        await db.Workshops.Where(w => partnerId == null || w.PartnerId == partnerId).OrderBy(w => w.Name).ToListAsync(cancellationToken);

    public void Add(Workshop workshop) => db.Workshops.Add(workshop);

    /// <summary>Stored open holds plus those added or released in this unit of work.</summary>
    public async Task<IReadOnlyList<ServiceHold>> ListOpenHoldsAsync(Guid? vehicleId, CancellationToken cancellationToken = default)
    {
        var stored = await db.Holds.Where(h => h.ReleasedAt == null && (vehicleId == null || h.VehicleId == vehicleId)).ToListAsync(cancellationToken);
        var added = db.ChangeTracker.Entries<ServiceHold>()
            .Where(e => e.State == EntityState.Added && (vehicleId == null || e.Entity.VehicleId == vehicleId))
            .Select(e => e.Entity);
        return stored.Concat(added).Distinct().Where(h => h.IsOpen).ToList();
    }

    public void Add(ServiceHold hold) => db.Holds.Add(hold);

    public Task<bool> AlertSentAsync(AlertKind kind, Guid vehicleId, string key, string level, CancellationToken cancellationToken = default) =>
        db.Alerts.AnyAsync(a => a.Kind == kind && a.VehicleId == vehicleId && a.Key == key && a.Level == level, cancellationToken);

    public void Add(MaintenanceAlert alert) => db.Alerts.Add(alert);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict("Maintenance.Concurrency", "The data was changed by another request; try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            return Error.Conflict("Maintenance.Duplicate", $"Already recorded ({pg.ConstraintName}).");
        }
    }
}
