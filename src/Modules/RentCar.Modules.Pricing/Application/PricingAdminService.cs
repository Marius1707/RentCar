using FluentValidation;
using RentCar.Modules.Pricing.Domain;
using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Pricing.Application;

/// <summary>
/// Pricing configuration of one company. Every operation is scoped by <c>partnerId</c>; controllers get
/// <see cref="TenantPricingAdminServiceProxy"/>, which enforces who may touch which company.
/// </summary>
public interface IPricingAdminService
{
    Task<Result<IReadOnlyList<TariffDto>>> ListTariffsAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<TariffDto>> CreateTariffAsync(Guid partnerId, TariffRequest request, CancellationToken cancellationToken = default);

    Task<Result<TariffDto>> UpdateTariffAsync(Guid partnerId, Guid tariffId, TariffRequest request, CancellationToken cancellationToken = default);

    Task<Result> DeleteTariffAsync(Guid partnerId, Guid tariffId, CancellationToken cancellationToken = default);

    Task<Result<PricingPolicyDto>> GetPolicyAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<PricingPolicyDto>> UpdatePolicyAsync(Guid partnerId, PricingPolicyRequest request, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<SeasonDto>>> ListSeasonsAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<SeasonDto>> CreateSeasonAsync(Guid partnerId, SeasonRequest request, CancellationToken cancellationToken = default);

    Task<Result<SeasonDto>> UpdateSeasonAsync(Guid partnerId, Guid seasonId, SeasonRequest request, CancellationToken cancellationToken = default);

    Task<Result> DeleteSeasonAsync(Guid partnerId, Guid seasonId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<PromoCodeDto>>> ListPromoCodesAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<PromoCodeDto>> CreatePromoCodeAsync(Guid partnerId, PromoCodeRequest request, CancellationToken cancellationToken = default);

    Task<Result<PromoCodeDto>> UpdatePromoCodeAsync(Guid partnerId, Guid promoCodeId, PromoCodeRequest request, CancellationToken cancellationToken = default);

    Task<Result> DeletePromoCodeAsync(Guid partnerId, Guid promoCodeId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ExtraOptionDto>>> ListExtrasAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<ExtraOptionDto>> CreateExtraAsync(Guid partnerId, ExtraOptionRequest request, CancellationToken cancellationToken = default);

    Task<Result<ExtraOptionDto>> UpdateExtraAsync(Guid partnerId, Guid extraId, ExtraOptionRequest request, CancellationToken cancellationToken = default);

    Task<Result> DeleteExtraAsync(Guid partnerId, Guid extraId, CancellationToken cancellationToken = default);
}

/// <summary>The real subject: business rules only, no access control.</summary>
internal sealed class PricingAdminService(
    IPricingRepository repository,
    IPartnerDirectory partnerDirectory,
    IFleetDirectory fleetDirectory,
    IValidator<TariffRequest> tariffValidator,
    IValidator<PricingPolicyRequest> policyValidator,
    IValidator<SeasonRequest> seasonValidator,
    IValidator<PromoCodeRequest> promoValidator,
    IValidator<ExtraOptionRequest> extraValidator) : IPricingAdminService
{
    // ---- Tariffs ----

    public async Task<Result<IReadOnlyList<TariffDto>>> ListTariffsAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        List((await repository.ListTariffsAsync(partnerId, cancellationToken)).Select(t => t.ToDto()));

    public async Task<Result<TariffDto>> CreateTariffAsync(Guid partnerId, TariffRequest request, CancellationToken cancellationToken = default)
    {
        if (await tariffValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;
        if (await EnsurePartnerAsync(partnerId, cancellationToken) is { } partnerError) return partnerError;

        var vehicleClass = await ResolveClassAsync(partnerId, request, cancellationToken);
        if (vehicleClass.IsFailure) return vehicleClass.Error;

        if (await repository.TariffExistsAsync(partnerId, vehicleClass.Value, request.VehicleId, null, cancellationToken))
        {
            return PricingErrors.DuplicateTariff;
        }

        var tariff = Tariff.Create(partnerId, vehicleClass.Value, request.VehicleId, request.HourlyRate, request.DailyRate, request.DepositAmount, request.IsActive);
        repository.Add(tariff);
        return await SaveAsync(tariff, t => t.ToDto(), cancellationToken);
    }

    public async Task<Result<TariffDto>> UpdateTariffAsync(Guid partnerId, Guid tariffId, TariffRequest request, CancellationToken cancellationToken = default)
    {
        if (await tariffValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;

        var tariff = await repository.GetTariffAsync(tariffId, cancellationToken);
        if (tariff is null || tariff.PartnerId != partnerId) return PricingErrors.NotFound("Tariff", tariffId);

        // The vehicle of a vehicle-specific tariff is fixed; its class follows the vehicle.
        var vehicleClass = tariff.VehicleId is null ? request.VehicleClass : tariff.VehicleClass;
        if (await repository.TariffExistsAsync(partnerId, vehicleClass, tariff.VehicleId, tariffId, cancellationToken))
        {
            return PricingErrors.DuplicateTariff;
        }

        tariff.Update(vehicleClass, request.HourlyRate, request.DailyRate, request.DepositAmount, request.IsActive);
        return await SaveAsync(tariff, t => t.ToDto(), cancellationToken);
    }

    public async Task<Result> DeleteTariffAsync(Guid partnerId, Guid tariffId, CancellationToken cancellationToken = default)
    {
        var tariff = await repository.GetTariffAsync(tariffId, cancellationToken);
        return tariff is null || tariff.PartnerId != partnerId
            ? PricingErrors.NotFound("Tariff", tariffId)
            : await RemoveAsync(tariff, cancellationToken);
    }

    // ---- Policy ----

    public async Task<Result<PricingPolicyDto>> GetPolicyAsync(Guid partnerId, CancellationToken cancellationToken = default)
    {
        var policy = await repository.GetPolicyAsync(partnerId, cancellationToken);
        return policy is null
            ? PricingPolicy.CreateDefault(partnerId).ToDto(isDefault: true)
            : policy.ToDto(isDefault: false);
    }

    public async Task<Result<PricingPolicyDto>> UpdatePolicyAsync(Guid partnerId, PricingPolicyRequest request, CancellationToken cancellationToken = default)
    {
        if (await policyValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;
        if (await EnsurePartnerAsync(partnerId, cancellationToken) is { } partnerError) return partnerError;

        var policy = await repository.GetPolicyAsync(partnerId, cancellationToken);
        if (policy is null)
        {
            policy = PricingPolicy.CreateDefault(partnerId);
            repository.Add(policy);
        }

        policy.Update(
            request.Currency,
            request.DurationTiers.Select(t => new DurationDiscountTier(t.MinDays, t.Percent)),
            request.WeekendSurchargePercent,
            request.CorporateDiscountPercent,
            request.BronzeDiscountPercent,
            request.SilverDiscountPercent,
            request.GoldDiscountPercent,
            request.YoungDriverMaxAge);

        return await SaveAsync(policy, p => p.ToDto(isDefault: false), cancellationToken);
    }

    // ---- Seasons ----

    public async Task<Result<IReadOnlyList<SeasonDto>>> ListSeasonsAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        List((await repository.ListSeasonsAsync(partnerId, cancellationToken)).Select(s => s.ToDto()));

    public async Task<Result<SeasonDto>> CreateSeasonAsync(Guid partnerId, SeasonRequest request, CancellationToken cancellationToken = default)
    {
        if (await seasonValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;
        if (await EnsurePartnerAsync(partnerId, cancellationToken) is { } partnerError) return partnerError;

        var season = Season.Create(partnerId, request.Name, request.StartDate, request.EndDate, request.Percent);
        repository.Add(season);
        return await SaveAsync(season, s => s.ToDto(), cancellationToken);
    }

    public async Task<Result<SeasonDto>> UpdateSeasonAsync(Guid partnerId, Guid seasonId, SeasonRequest request, CancellationToken cancellationToken = default)
    {
        if (await seasonValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;

        var season = await repository.GetSeasonAsync(seasonId, cancellationToken);
        if (season is null || season.PartnerId != partnerId) return PricingErrors.NotFound("Season", seasonId);

        season.Update(request.Name, request.StartDate, request.EndDate, request.Percent);
        return await SaveAsync(season, s => s.ToDto(), cancellationToken);
    }

    public async Task<Result> DeleteSeasonAsync(Guid partnerId, Guid seasonId, CancellationToken cancellationToken = default)
    {
        var season = await repository.GetSeasonAsync(seasonId, cancellationToken);
        return season is null || season.PartnerId != partnerId
            ? PricingErrors.NotFound("Season", seasonId)
            : await RemoveAsync(season, cancellationToken);
    }

    // ---- Promo codes ----

    public async Task<Result<IReadOnlyList<PromoCodeDto>>> ListPromoCodesAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        List((await repository.ListPromoCodesAsync(partnerId, cancellationToken)).Select(p => p.ToDto()));

    public async Task<Result<PromoCodeDto>> CreatePromoCodeAsync(Guid partnerId, PromoCodeRequest request, CancellationToken cancellationToken = default)
    {
        if (await promoValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;
        if (await EnsurePartnerAsync(partnerId, cancellationToken) is { } partnerError) return partnerError;

        var code = PromoCode.Normalize(request.Code);
        if (await repository.PromoCodeExistsAsync(partnerId, code, null, cancellationToken)) return PricingErrors.DuplicatePromoCode(code);

        var promo = PromoCode.Create(partnerId, code, request.DiscountType, request.Value, request.ValidFrom, request.ValidTo, request.MaxUses, request.IsActive);
        repository.Add(promo);
        return await SaveAsync(promo, p => p.ToDto(), cancellationToken);
    }

    public async Task<Result<PromoCodeDto>> UpdatePromoCodeAsync(Guid partnerId, Guid promoCodeId, PromoCodeRequest request, CancellationToken cancellationToken = default)
    {
        if (await promoValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;

        var promo = await repository.GetPromoCodeAsync(promoCodeId, cancellationToken);
        if (promo is null || promo.PartnerId != partnerId) return PricingErrors.NotFound("PromoCode", promoCodeId);

        var code = PromoCode.Normalize(request.Code);
        if (await repository.PromoCodeExistsAsync(partnerId, code, promoCodeId, cancellationToken)) return PricingErrors.DuplicatePromoCode(code);

        promo.Update(code, request.DiscountType, request.Value, request.ValidFrom, request.ValidTo, request.MaxUses, request.IsActive);
        return await SaveAsync(promo, p => p.ToDto(), cancellationToken);
    }

    public async Task<Result> DeletePromoCodeAsync(Guid partnerId, Guid promoCodeId, CancellationToken cancellationToken = default)
    {
        var promo = await repository.GetPromoCodeAsync(promoCodeId, cancellationToken);
        return promo is null || promo.PartnerId != partnerId
            ? PricingErrors.NotFound("PromoCode", promoCodeId)
            : await RemoveAsync(promo, cancellationToken);
    }

    // ---- Extras ----

    public async Task<Result<IReadOnlyList<ExtraOptionDto>>> ListExtrasAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        List((await repository.ListExtrasAsync(partnerId, cancellationToken)).Select(e => e.ToDto()));

    public async Task<Result<ExtraOptionDto>> CreateExtraAsync(Guid partnerId, ExtraOptionRequest request, CancellationToken cancellationToken = default)
    {
        if (await extraValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;
        if (await EnsurePartnerAsync(partnerId, cancellationToken) is { } partnerError) return partnerError;
        if (await repository.ExtraExistsAsync(partnerId, request.Type, null, cancellationToken)) return PricingErrors.DuplicateExtra(request.Type);

        var extra = ExtraOption.Create(partnerId, request.Type, request.Name, request.PriceType, request.Price, request.IsActive);
        repository.Add(extra);
        return await SaveAsync(extra, e => e.ToDto(), cancellationToken);
    }

    public async Task<Result<ExtraOptionDto>> UpdateExtraAsync(Guid partnerId, Guid extraId, ExtraOptionRequest request, CancellationToken cancellationToken = default)
    {
        if (await extraValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;

        var extra = await repository.GetExtraAsync(extraId, cancellationToken);
        if (extra is null || extra.PartnerId != partnerId) return PricingErrors.NotFound("Extra", extraId);

        // The type identifies the catalogue entry; only name, price and status change.
        extra.Update(request.Name, request.PriceType, request.Price, request.IsActive);
        return await SaveAsync(extra, e => e.ToDto(), cancellationToken);
    }

    public async Task<Result> DeleteExtraAsync(Guid partnerId, Guid extraId, CancellationToken cancellationToken = default)
    {
        var extra = await repository.GetExtraAsync(extraId, cancellationToken);
        return extra is null || extra.PartnerId != partnerId
            ? PricingErrors.NotFound("Extra", extraId)
            : await RemoveAsync(extra, cancellationToken);
    }

    // ---- helpers ----

    private async Task<Error?> EnsurePartnerAsync(Guid partnerId, CancellationToken cancellationToken) =>
        await partnerDirectory.PartnerExistsAsync(partnerId, cancellationToken) ? null : PricingErrors.PartnerNotFound(partnerId);

    /// <summary>For a vehicle-specific tariff the class comes from the vehicle, which must belong to the partner.</summary>
    private async Task<Result<VehicleClass>> ResolveClassAsync(Guid partnerId, TariffRequest request, CancellationToken cancellationToken)
    {
        if (request.VehicleId is not { } vehicleId)
        {
            return request.VehicleClass;
        }

        var vehicle = await fleetDirectory.GetVehicleAsync(vehicleId, cancellationToken);
        return vehicle is null || vehicle.PartnerId != partnerId
            ? PricingErrors.VehicleNotFound(vehicleId)
            : vehicle.Class;
    }

    private async Task<Result<TDto>> SaveAsync<TEntity, TDto>(TEntity entity, Func<TEntity, TDto> map, CancellationToken cancellationToken)
    {
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : map(entity);
    }

    private async Task<Result> RemoveAsync(AggregateRoot entity, CancellationToken cancellationToken)
    {
        repository.Remove(entity);
        return await repository.SaveChangesAsync(cancellationToken);
    }

    private static Result<IReadOnlyList<T>> List<T>(IEnumerable<T> items) => Result.Success<IReadOnlyList<T>>(items.ToList());
}
