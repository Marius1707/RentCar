using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RentCar.Modules.Maintenance.Application;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Modules.Maintenance.Infrastructure.Persistence;

namespace RentCar.Modules.Maintenance.Infrastructure;

/// <summary>Snapshot of the closed work orders, for rebuilding Reporting's read model (Shared <see cref="IMaintenanceReportingSource"/>).</summary>
internal sealed class MaintenanceReportingSource(MaintenanceDbContext db, IOptions<MaintenanceOptions> options) : IMaintenanceReportingSource
{
    public async Task<IReadOnlyList<WorkOrderSnapshot>> ListClosedWorkOrdersAsync(CancellationToken cancellationToken = default) =>
        (await db.WorkOrders.AsNoTracking().Where(o => o.Status == WorkOrderStatus.Closed && o.ClosedAt != null).ToListAsync(cancellationToken))
        .Select(o => new WorkOrderSnapshot(o.Id, o.PartnerId, o.VehicleId, o.Number, o.Kind.ToString(), o.Title, o.TotalCost, options.Value.Currency, o.ClosedAt!.Value))
        .ToList();
}
