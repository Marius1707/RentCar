using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Inspections.Infrastructure.Persistence;

namespace RentCar.Modules.Inspections.Infrastructure;

/// <summary>Snapshot of every damage case, for rebuilding Reporting's read model (Shared <see cref="IDamageReportingSource"/>).</summary>
internal sealed class DamageReportingSource(InspectionsDbContext db) : IDamageReportingSource
{
    public async Task<IReadOnlyList<DamageCaseSnapshot>> ListDamageCasesAsync(CancellationToken cancellationToken = default) =>
        (await db.DamageCases.AsNoTracking().ToListAsync(cancellationToken))
        .Select(c => new DamageCaseSnapshot(
            c.Id, c.PartnerId, c.VehicleId, c.BookingId, c.CustomerId, c.Description, c.Severity, c.IsLate, c.Status.ToString(),
            c.SuggestedCost, c.EstimatedCost, c.ApprovedAmount, c.ClientCharge, c.Currency, c.OpenedAt, c.ApprovedAt, c.ClosedAt))
        .ToList();
}
