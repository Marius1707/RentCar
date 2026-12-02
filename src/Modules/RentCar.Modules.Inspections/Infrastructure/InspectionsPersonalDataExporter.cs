using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Inspections.Infrastructure.Persistence;

namespace RentCar.Modules.Inspections.Infrastructure;

/// <summary>Inspections' part of a client's data export: inspections of his rentals and the damage cases charged to him.</summary>
internal sealed class InspectionsPersonalDataExporter(InspectionsDbContext db) : IPersonalDataExporter
{
    public string Section => "inspections";

    public async Task<object?> ExportAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        var inspections = await db.Inspections.AsNoTracking().Where(i => i.CustomerId == customerId).ToListAsync(cancellationToken);
        var cases = await db.DamageCases.AsNoTracking().Where(c => c.CustomerId == customerId).ToListAsync(cancellationToken);
        if (inspections.Count + cases.Count == 0) return null;
        return new
        {
            inspections = inspections.Select(i => new { i.Id, kind = i.GetType().Name, i.BookingId, i.VehicleId, status = i.Status.ToString(), i.CreatedAt }),
            damageCases = cases.Select(c => new { c.Id, c.BookingId, c.Description, c.Severity, status = c.Status.ToString(), c.ApprovedAmount, c.ClientCharge, c.OpenedAt, c.ClosedAt })
        };
    }
}
