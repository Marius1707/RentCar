using RentCar.Modules.Pricing.Domain;
using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Pricing.Application;

/// <summary>Implements the Shared <see cref="IPriceQuoteProvider"/> contract on top of <see cref="IPriceQuoteService"/>.</summary>
internal sealed class PriceQuoteProvider(
    IPriceQuoteService quotes,
    IPricingRepository repository,
    IClock clock) : IPriceQuoteProvider
{
    public async Task<Result<PriceQuoteResult>> QuoteAsync(PriceQuoteQuery query, CancellationToken cancellationToken = default)
    {
        var request = new PriceQuoteRequest(
            query.PartnerId,
            query.VehicleId,
            VehicleClass: null,
            query.PickupAt,
            query.ReturnAt,
            query.Extras.Select(e => new QuoteExtraRequest(e.Type, e.Quantity)).ToList(),
            query.PromoCode,
            new QuoteCustomerRequest(query.DriverDateOfBirth, query.LoyaltyTier, query.IsCorporate));

        var quote = await quotes.QuoteAsync(request, cancellationToken);
        if (quote.IsFailure)
        {
            return quote.Error;
        }

        var q = quote.Value;
        return new PriceQuoteResult(
            q.Currency,
            q.Total,
            q.Deposit,
            q.PromoDiscount,
            q.Strategy,
            q.Breakdown.Select(l => new PriceQuoteLine(l.Kind.ToString(), l.Description, l.Amount, l.Extra?.ToString())).ToList());
    }

    public async Task<Result> RegisterPromoCodeUseAsync(Guid partnerId, string promoCode, CancellationToken cancellationToken = default)
    {
        var code = PromoCode.Normalize(promoCode);
        var promo = await repository.GetPromoCodeForUpdateAsync(partnerId, code, cancellationToken);
        if (promo is null)
        {
            return PricingErrors.PromoNotFound(code);
        }

        var used = promo.RegisterUse(clock.Today);
        return used.IsFailure ? used : await repository.SaveChangesAsync(cancellationToken);
    }
}
