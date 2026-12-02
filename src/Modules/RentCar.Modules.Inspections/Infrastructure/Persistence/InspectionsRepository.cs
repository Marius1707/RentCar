using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Inspections.Infrastructure.Persistence;

internal sealed class InspectionsRepository(InspectionsDbContext db) : IInspectionsRepository
{
    public async Task<Inspection?> GetAsync(Guid inspectionId, CancellationToken cancellationToken = default) =>
        db.ChangeTracker.Entries<Inspection>().FirstOrDefault(e => e.Entity.Id == inspectionId)?.Entity
        ?? await db.Inspections.FirstOrDefaultAsync(i => i.Id == inspectionId, cancellationToken);

    public async Task<Inspection?> GetForBookingAsync(Guid bookingId, InspectionKind kind, CancellationToken cancellationToken = default) =>
        db.ChangeTracker.Entries<Inspection>().FirstOrDefault(e => e.Entity.BookingId == bookingId && e.Entity.Kind == kind)?.Entity
        ?? await db.Inspections.FirstOrDefaultAsync(i => i.BookingId == bookingId && i.Kind == kind, cancellationToken);

    public async Task<IReadOnlyList<Inspection>> ListAsync(InspectionFilter filter, CancellationToken cancellationToken = default)
    {
        var query = db.Inspections.AsQueryable();
        if (filter.PartnerId is { } partnerId) query = query.Where(i => i.PartnerId == partnerId);
        if (filter.BookingId is { } bookingId) query = query.Where(i => i.BookingId == bookingId);
        if (filter.VehicleId is { } vehicleId) query = query.Where(i => i.VehicleId == vehicleId);
        if (filter.Kind is { } kind) query = query.Where(i => i.Kind == kind);
        if (filter.Status is { } status) query = query.Where(i => i.Status == status);
        if (filter.CustomerId is { } customerId) query = query.Where(i => i.CustomerId == customerId);
        return await query.OrderByDescending(i => i.StartedAt).Take(200).ToListAsync(cancellationToken);
    }

    public void Add(Inspection inspection) => db.Inspections.Add(inspection);

    public Task<DamageCase?> GetCaseAsync(Guid caseId, CancellationToken cancellationToken = default) =>
        db.DamageCases.FirstOrDefaultAsync(c => c.Id == caseId, cancellationToken);

    public async Task<IReadOnlyList<DamageCase>> ListCasesAsync(DamageCaseFilter filter, CancellationToken cancellationToken = default)
    {
        var query = db.DamageCases.AsQueryable();
        if (filter.PartnerId is { } partnerId) query = query.Where(c => c.PartnerId == partnerId);
        if (filter.BookingId is { } bookingId) query = query.Where(c => c.BookingId == bookingId);
        if (filter.Status is { } status) query = query.Where(c => c.Status == status);
        return await query.OrderByDescending(c => c.OpenedAt).Take(200).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DamageCase>> ListCasesForInspectionAsync(Guid inspectionId, CancellationToken cancellationToken = default)
    {
        // Cases opened in this unit of work (not saved yet) count too.
        var pending = db.ChangeTracker.Entries<DamageCase>().Where(e => e.State == EntityState.Added && e.Entity.InspectionId == inspectionId).Select(e => e.Entity);
        var stored = await db.DamageCases.Where(c => c.InspectionId == inspectionId).ToListAsync(cancellationToken);
        return stored.Concat(pending.Where(p => stored.All(s => s.Id != p.Id))).OrderBy(c => c.OpenedAt).ToList();
    }

    public void Add(DamageCase damageCase) => db.DamageCases.Add(damageCase);

    public Task<DamageRateCard?> GetRateCardAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        db.RateCards.FirstOrDefaultAsync(r => r.PartnerId == partnerId, cancellationToken);

    public void Add(DamageRateCard rateCard) => db.RateCards.Add(rateCard);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict("Inspections.Concurrency", "The inspection was changed by another request; try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            return Error.Conflict("Inspections.Duplicate", $"Already recorded ({pg.ConstraintName}).");
        }
    }
}
