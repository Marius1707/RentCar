using RentCar.Modules.Pricing.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Pricing.Application;

/// <summary>
/// PROXY pattern (spec §12, #9) — the same multi-tenant protection proxy as in Partners and Fleet.
/// Admin: any company. Operator: only their own company (another company → 404). Other roles: 403.
/// </summary>
internal sealed class TenantPricingAdminServiceProxy(IPricingAdminService inner, ICurrentUser currentUser) : IPricingAdminService
{
    public Task<Result<IReadOnlyList<TariffDto>>> ListTariffsAsync(Guid partnerId, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.ListTariffsAsync(partnerId, ct));

    public Task<Result<TariffDto>> CreateTariffAsync(Guid partnerId, TariffRequest request, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.CreateTariffAsync(partnerId, request, ct));

    public Task<Result<TariffDto>> UpdateTariffAsync(Guid partnerId, Guid tariffId, TariffRequest request, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.UpdateTariffAsync(partnerId, tariffId, request, ct));

    public Task<Result> DeleteTariffAsync(Guid partnerId, Guid tariffId, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.DeleteTariffAsync(partnerId, tariffId, ct));

    public Task<Result<PricingPolicyDto>> GetPolicyAsync(Guid partnerId, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.GetPolicyAsync(partnerId, ct));

    public Task<Result<PricingPolicyDto>> UpdatePolicyAsync(Guid partnerId, PricingPolicyRequest request, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.UpdatePolicyAsync(partnerId, request, ct));

    public Task<Result<IReadOnlyList<SeasonDto>>> ListSeasonsAsync(Guid partnerId, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.ListSeasonsAsync(partnerId, ct));

    public Task<Result<SeasonDto>> CreateSeasonAsync(Guid partnerId, SeasonRequest request, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.CreateSeasonAsync(partnerId, request, ct));

    public Task<Result<SeasonDto>> UpdateSeasonAsync(Guid partnerId, Guid seasonId, SeasonRequest request, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.UpdateSeasonAsync(partnerId, seasonId, request, ct));

    public Task<Result> DeleteSeasonAsync(Guid partnerId, Guid seasonId, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.DeleteSeasonAsync(partnerId, seasonId, ct));

    public Task<Result<IReadOnlyList<PromoCodeDto>>> ListPromoCodesAsync(Guid partnerId, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.ListPromoCodesAsync(partnerId, ct));

    public Task<Result<PromoCodeDto>> CreatePromoCodeAsync(Guid partnerId, PromoCodeRequest request, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.CreatePromoCodeAsync(partnerId, request, ct));

    public Task<Result<PromoCodeDto>> UpdatePromoCodeAsync(Guid partnerId, Guid promoCodeId, PromoCodeRequest request, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.UpdatePromoCodeAsync(partnerId, promoCodeId, request, ct));

    public Task<Result> DeletePromoCodeAsync(Guid partnerId, Guid promoCodeId, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.DeletePromoCodeAsync(partnerId, promoCodeId, ct));

    public Task<Result<IReadOnlyList<ExtraOptionDto>>> ListExtrasAsync(Guid partnerId, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.ListExtrasAsync(partnerId, ct));

    public Task<Result<ExtraOptionDto>> CreateExtraAsync(Guid partnerId, ExtraOptionRequest request, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.CreateExtraAsync(partnerId, request, ct));

    public Task<Result<ExtraOptionDto>> UpdateExtraAsync(Guid partnerId, Guid extraId, ExtraOptionRequest request, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.UpdateExtraAsync(partnerId, extraId, request, ct));

    public Task<Result> DeleteExtraAsync(Guid partnerId, Guid extraId, CancellationToken ct = default) =>
        Guard(partnerId, () => inner.DeleteExtraAsync(partnerId, extraId, ct));

    /// <summary>Null when allowed, otherwise the error to return instead of calling the real service.</summary>
    private Error? Check(Guid partnerId)
    {
        if (!currentUser.CanAccessPartner(partnerId))
        {
            return PricingErrors.PartnerNotFound(partnerId);
        }

        return currentUser.IsInRole(UserRole.Admin, UserRole.Operator) ? null : PricingErrors.Forbidden;
    }

    private Task<Result<T>> Guard<T>(Guid partnerId, Func<Task<Result<T>>> call) =>
        Check(partnerId) is { } error ? Task.FromResult<Result<T>>(error) : call();

    private Task<Result> Guard(Guid partnerId, Func<Task<Result>> call) =>
        Check(partnerId) is { } error ? Task.FromResult(Result.Failure(error)) : call();
}
