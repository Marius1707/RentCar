using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RentCar.Modules.Pricing.Application;
using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Pricing.Api;

/// <summary>Public price quote.</summary>
[ApiController]
[Route("api/pricing")]
[Produces("application/json")]
public sealed class QuoteController(IPriceQuoteService quotes) : ControllerBase
{
    /// <summary>
    /// Detailed price for a vehicle (or class) of a company over an interval: base price, duration discount,
    /// season / weekend, each extra, young-driver fee, promo code, deposit and total.
    /// </summary>
    [HttpPost("quote")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Public)]
    [ProducesResponseType<PriceQuoteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Quote(PriceQuoteRequest request, CancellationToken cancellationToken)
    {
        var result = await quotes.QuoteAsync(request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }
}

/// <summary>
/// Pricing configuration of a company: tariffs, policy (duration tiers, weekend, B2B, loyalty), seasons,
/// promo codes and extras. Admin, or the Operator of that company (multi-tenant proxy).
/// </summary>
[ApiController]
[Route("api/pricing/partners/{partnerId:guid}")]
[Produces("application/json")]
[Authorize(Roles = Roles.AdminOrOperator)]
public sealed class PricingConfigurationController(IPricingAdminService pricing) : ControllerBase
{
    // Tariffs
    [HttpGet("tariffs")]
    [ProducesResponseType<IReadOnlyList<TariffDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> ListTariffs(Guid partnerId, CancellationToken ct) => Ok(await pricing.ListTariffsAsync(partnerId, ct));

    [HttpPost("tariffs")]
    [ProducesResponseType<TariffDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateTariff(Guid partnerId, TariffRequest request, CancellationToken ct) => Created(await pricing.CreateTariffAsync(partnerId, request, ct));

    [HttpPut("tariffs/{tariffId:guid}")]
    public async Task<IActionResult> UpdateTariff(Guid partnerId, Guid tariffId, TariffRequest request, CancellationToken ct) => Ok(await pricing.UpdateTariffAsync(partnerId, tariffId, request, ct));

    [HttpDelete("tariffs/{tariffId:guid}")]
    public async Task<IActionResult> DeleteTariff(Guid partnerId, Guid tariffId, CancellationToken ct) => NoContent(await pricing.DeleteTariffAsync(partnerId, tariffId, ct));

    // Policy
    /// <summary>Returns the stored policy, or the spec defaults (IsDefault = true) if none is stored.</summary>
    [HttpGet("policy")]
    [ProducesResponseType<PricingPolicyDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPolicy(Guid partnerId, CancellationToken ct) => Ok(await pricing.GetPolicyAsync(partnerId, ct));

    [HttpPut("policy")]
    [ProducesResponseType<PricingPolicyDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePolicy(Guid partnerId, PricingPolicyRequest request, CancellationToken ct) => Ok(await pricing.UpdatePolicyAsync(partnerId, request, ct));

    // Seasons
    [HttpGet("seasons")]
    [ProducesResponseType<IReadOnlyList<SeasonDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> ListSeasons(Guid partnerId, CancellationToken ct) => Ok(await pricing.ListSeasonsAsync(partnerId, ct));

    [HttpPost("seasons")]
    [ProducesResponseType<SeasonDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateSeason(Guid partnerId, SeasonRequest request, CancellationToken ct) => Created(await pricing.CreateSeasonAsync(partnerId, request, ct));

    [HttpPut("seasons/{seasonId:guid}")]
    public async Task<IActionResult> UpdateSeason(Guid partnerId, Guid seasonId, SeasonRequest request, CancellationToken ct) => Ok(await pricing.UpdateSeasonAsync(partnerId, seasonId, request, ct));

    [HttpDelete("seasons/{seasonId:guid}")]
    public async Task<IActionResult> DeleteSeason(Guid partnerId, Guid seasonId, CancellationToken ct) => NoContent(await pricing.DeleteSeasonAsync(partnerId, seasonId, ct));

    // Promo codes
    [HttpGet("promo-codes")]
    [ProducesResponseType<IReadOnlyList<PromoCodeDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> ListPromoCodes(Guid partnerId, CancellationToken ct) => Ok(await pricing.ListPromoCodesAsync(partnerId, ct));

    [HttpPost("promo-codes")]
    [ProducesResponseType<PromoCodeDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreatePromoCode(Guid partnerId, PromoCodeRequest request, CancellationToken ct) => Created(await pricing.CreatePromoCodeAsync(partnerId, request, ct));

    [HttpPut("promo-codes/{promoCodeId:guid}")]
    public async Task<IActionResult> UpdatePromoCode(Guid partnerId, Guid promoCodeId, PromoCodeRequest request, CancellationToken ct) => Ok(await pricing.UpdatePromoCodeAsync(partnerId, promoCodeId, request, ct));

    [HttpDelete("promo-codes/{promoCodeId:guid}")]
    public async Task<IActionResult> DeletePromoCode(Guid partnerId, Guid promoCodeId, CancellationToken ct) => NoContent(await pricing.DeletePromoCodeAsync(partnerId, promoCodeId, ct));

    // Extras
    [HttpGet("extras")]
    [ProducesResponseType<IReadOnlyList<ExtraOptionDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> ListExtras(Guid partnerId, CancellationToken ct) => Ok(await pricing.ListExtrasAsync(partnerId, ct));

    [HttpPost("extras")]
    [ProducesResponseType<ExtraOptionDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateExtra(Guid partnerId, ExtraOptionRequest request, CancellationToken ct) => Created(await pricing.CreateExtraAsync(partnerId, request, ct));

    [HttpPut("extras/{extraId:guid}")]
    public async Task<IActionResult> UpdateExtra(Guid partnerId, Guid extraId, ExtraOptionRequest request, CancellationToken ct) => Ok(await pricing.UpdateExtraAsync(partnerId, extraId, request, ct));

    [HttpDelete("extras/{extraId:guid}")]
    public async Task<IActionResult> DeleteExtra(Guid partnerId, Guid extraId, CancellationToken ct) => NoContent(await pricing.DeleteExtraAsync(partnerId, extraId, ct));

    private IActionResult Ok<T>(Result<T> result) => result.IsSuccess ? base.Ok(result.Value) : result.Error.ToProblem();

    private IActionResult Created<T>(Result<T> result) =>
        result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.Error.ToProblem();

    private IActionResult NoContent(Result result) => result.IsSuccess ? base.NoContent() : result.Error.ToProblem();
}

/// <summary>An extra a client can add to a booking of this company (public catalogue).</summary>
public sealed record PublicExtraDto(ExtraType Type, string Name, ExtraPriceType PriceType, decimal Price);

/// <summary>Public catalogue of a company's extras, for the booking configurator (anonymous).</summary>
[ApiController]
[Route("api/catalog/partners/{partnerId:guid}/extras")]
[Produces("application/json")]
[AllowAnonymous]
public sealed class PublicExtrasController(IPricingRepository repository) : ControllerBase
{
    /// <summary>Active extras that can be requested (the young-driver fee and the one-way drop-off are added automatically).</summary>
    [HttpGet]
    [EnableRateLimiting(RateLimitPolicies.Public)]
    [ProducesResponseType<IReadOnlyList<PublicExtraDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(Guid partnerId, CancellationToken cancellationToken)
    {
        var extras = await repository.ListExtrasAsync(partnerId, cancellationToken);
        return Ok(extras
            .Where(e => e.IsActive && e.Type is not ExtraType.YoungDriverFee and not ExtraType.OneWayDropOff)
            .OrderBy(e => e.Type)
            .Select(e => new PublicExtraDto(e.Type, e.Name, e.PriceType, e.Price))
            .ToList());
    }
}
