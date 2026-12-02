using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Pricing.Application;

public interface IPricingRepository
{
    // Tariffs
    Task<IReadOnlyList<Tariff>> ListTariffsAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Tariff?> GetTariffAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Vehicle-specific active tariff if any, otherwise the active class tariff.</summary>
    Task<Tariff?> FindTariffForQuoteAsync(Guid partnerId, Guid? vehicleId, VehicleClass vehicleClass, CancellationToken cancellationToken = default);

    Task<bool> TariffExistsAsync(Guid partnerId, VehicleClass vehicleClass, Guid? vehicleId, Guid? excludeId, CancellationToken cancellationToken = default);

    // Policy
    Task<PricingPolicy?> GetPolicyAsync(Guid partnerId, CancellationToken cancellationToken = default);

    // Seasons
    Task<IReadOnlyList<Season>> ListSeasonsAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Season>> ListSeasonsOverlappingAsync(Guid partnerId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

    Task<Season?> GetSeasonAsync(Guid id, CancellationToken cancellationToken = default);

    // Promo codes
    Task<IReadOnlyList<PromoCode>> ListPromoCodesAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<PromoCode?> GetPromoCodeAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PromoCode?> FindPromoCodeAsync(Guid partnerId, string normalizedCode, CancellationToken cancellationToken = default);

    /// <summary>Tracked, for updating the usage counter.</summary>
    Task<PromoCode?> GetPromoCodeForUpdateAsync(Guid partnerId, string normalizedCode, CancellationToken cancellationToken = default);

    Task<bool> PromoCodeExistsAsync(Guid partnerId, string normalizedCode, Guid? excludeId, CancellationToken cancellationToken = default);

    // Extras
    Task<IReadOnlyList<ExtraOption>> ListExtrasAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<ExtraOption?> GetExtraAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> ExtraExistsAsync(Guid partnerId, ExtraType type, Guid? excludeId, CancellationToken cancellationToken = default);

    void Add(AggregateRoot entity);

    void Remove(AggregateRoot entity);

    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}
