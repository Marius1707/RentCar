using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Modules.Fleet.Infrastructure.Persistence;

namespace RentCar.Modules.Fleet.Infrastructure;

/// <summary>Snapshot of every vehicle and its latest documents, for rebuilding Reporting's read model (Shared <see cref="IFleetReportingSource"/>).</summary>
internal sealed class FleetReportingSource(FleetDbContext dbContext) : IFleetReportingSource
{
    public async Task<IReadOnlyList<VehicleSnapshot>> ListVehiclesAsync(CancellationToken cancellationToken = default) =>
        (await dbContext.Vehicles.AsNoTracking().ToListAsync(cancellationToken))
        .Select(v => new VehicleSnapshot(
            v.Id, v.PartnerId, v.CurrentLocationId, v.Class, v.RegistrationNumber, v.Make, v.Model, v.Status.ToString(), v.CreatedAt,
            v.Status == VehicleStatus.Decommissioned ? v.UpdatedAt ?? v.CreatedAt : null))
        .ToList();

    public async Task<IReadOnlyList<VehicleDocumentSnapshot>> ListLatestDocumentsAsync(CancellationToken cancellationToken = default)
    {
        var partners = await dbContext.Vehicles.AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.PartnerId, cancellationToken);
        var documents = await dbContext.VehicleDocuments.AsNoTracking().ToListAsync(cancellationToken);
        return documents
            .Where(d => partners.ContainsKey(d.VehicleId))
            .GroupBy(d => (d.VehicleId, d.Type))
            .Select(g => g.OrderByDescending(d => d.ExpiresOn).First())
            .Select(d => new VehicleDocumentSnapshot(d.VehicleId, partners[d.VehicleId], d.Type.ToString().ToUpperInvariant(), d.ValidFrom, d.ExpiresOn))
            .ToList();
    }
}
