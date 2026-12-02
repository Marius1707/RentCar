using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Pricing.Application;
using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Pricing.Infrastructure.Persistence;

internal sealed class PricingRepository(PricingDbContext db) : IPricingRepository
{
    public async Task<IReadOnlyList<Tariff>> ListTariffsAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        await db.Tariffs.Where(t => t.PartnerId == partnerId)
            .OrderBy(t => t.VehicleClass).ThenBy(t => t.VehicleId)
            .ToListAsync(cancellationToken);

    public Task<Tariff?> GetTariffAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Tariffs.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<Tariff?> FindTariffForQuoteAsync(Guid partnerId, Guid? vehicleId, VehicleClass vehicleClass, CancellationToken cancellationToken = default)
    {
        var active = db.Tariffs.AsNoTracking().Where(t => t.PartnerId == partnerId && t.IsActive);

        if (vehicleId is not null)
        {
            var vehicleTariff = await active.FirstOrDefaultAsync(t => t.VehicleId == vehicleId, cancellationToken);
            if (vehicleTariff is not null)
            {
                return vehicleTariff;
            }
        }

        return await active.FirstOrDefaultAsync(t => t.VehicleId == null && t.VehicleClass == vehicleClass, cancellationToken);
    }

    public Task<bool> TariffExistsAsync(Guid partnerId, VehicleClass vehicleClass, Guid? vehicleId, Guid? excludeId, CancellationToken cancellationToken = default) =>
        db.Tariffs.AnyAsync(
            t => t.PartnerId == partnerId
                 && t.Id != excludeId
                 && (vehicleId == null ? t.VehicleId == null && t.VehicleClass == vehicleClass : t.VehicleId == vehicleId),
            cancellationToken);

    public Task<PricingPolicy?> GetPolicyAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        db.Policies.FirstOrDefaultAsync(p => p.PartnerId == partnerId, cancellationToken);

    public async Task<IReadOnlyList<Season>> ListSeasonsAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        await db.Seasons.Where(s => s.PartnerId == partnerId).OrderBy(s => s.StartDate).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Season>> ListSeasonsOverlappingAsync(Guid partnerId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default) =>
        await db.Seasons.AsNoTracking()
            .Where(s => s.PartnerId == partnerId && s.StartDate <= to && s.EndDate >= from)
            .ToListAsync(cancellationToken);

    public Task<Season?> GetSeasonAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Seasons.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<IReadOnlyList<PromoCode>> ListPromoCodesAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        await db.PromoCodes.Where(p => p.PartnerId == partnerId).OrderBy(p => p.Code).ToListAsync(cancellationToken);

    public Task<PromoCode?> GetPromoCodeAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.PromoCodes.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<PromoCode?> FindPromoCodeAsync(Guid partnerId, string normalizedCode, CancellationToken cancellationToken = default) =>
        db.PromoCodes.AsNoTracking().FirstOrDefaultAsync(p => p.PartnerId == partnerId && p.Code == normalizedCode, cancellationToken);

    public Task<PromoCode?> GetPromoCodeForUpdateAsync(Guid partnerId, string normalizedCode, CancellationToken cancellationToken = default) =>
        db.PromoCodes.FirstOrDefaultAsync(p => p.PartnerId == partnerId && p.Code == normalizedCode, cancellationToken);

    public Task<bool> PromoCodeExistsAsync(Guid partnerId, string normalizedCode, Guid? excludeId, CancellationToken cancellationToken = default) =>
        db.PromoCodes.AnyAsync(p => p.PartnerId == partnerId && p.Code == normalizedCode && p.Id != excludeId, cancellationToken);

    public async Task<IReadOnlyList<ExtraOption>> ListExtrasAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        await db.Extras.Where(e => e.PartnerId == partnerId).OrderBy(e => e.Type).ToListAsync(cancellationToken);

    public Task<ExtraOption?> GetExtraAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Extras.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    public Task<bool> ExtraExistsAsync(Guid partnerId, ExtraType type, Guid? excludeId, CancellationToken cancellationToken = default) =>
        db.Extras.AnyAsync(e => e.PartnerId == partnerId && e.Type == type && e.Id != excludeId, cancellationToken);

    public void Add(AggregateRoot entity) => db.Add(entity);

    public void Remove(AggregateRoot entity) => db.Remove(entity);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict("Pricing.ConcurrencyConflict", "The data was modified by someone else. Reload and try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Error.Conflict("Pricing.Duplicate", "An entry with the same unique key already exists.");
        }
    }
}
