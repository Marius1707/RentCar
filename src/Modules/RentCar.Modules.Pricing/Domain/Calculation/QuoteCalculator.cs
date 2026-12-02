using RentCar.Modules.Pricing.Domain.Calculation.Components;
using RentCar.Modules.Pricing.Domain.Calculation.Strategies;
using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Results;

namespace RentCar.Modules.Pricing.Domain.Calculation;

public sealed record RequestedExtra(ExtraType Type, int Quantity = 1);

/// <summary>Everything needed to price a rental, already loaded from storage.</summary>
public sealed record QuoteInput(
    RentalPeriod Period,
    RentalRates Rates,
    decimal Deposit,
    PricingPolicy Policy,
    IReadOnlyList<Season> Seasons,
    IReadOnlyCollection<ExtraOption> ExtrasCatalog,
    IReadOnlyList<RequestedExtra> RequestedExtras,
    CustomerProfile Customer,
    string? PromoCodeText,
    PromoCode? Promo,
    DateOnly Today);

public sealed record Quote(
    string Strategy,
    string Currency,
    int ChargedDays,
    int? ChargedHours,
    IReadOnlyList<PriceLine> Lines,
    decimal RentalPrice,
    decimal ExtrasTotal,
    decimal Subtotal,
    decimal PromoDiscount,
    decimal Total,
    decimal Deposit,
    bool YoungDriverFeeApplied);

/// <summary>
/// Pure price calculation: Strategy for the rental price, Decorators for the extras, then the promo code
/// and the deposit. Every line is rounded to 2 decimals and the totals are sums of those lines.
/// </summary>
public sealed class QuoteCalculator(IPricingStrategyResolver strategyResolver)
{
    public Result<Quote> Calculate(QuoteInput input)
    {
        var context = new PricingContext(input.Period, input.Rates, input.Policy, input.Seasons, input.Customer);

        // 1. STRATEGY: rental price without extras.
        var strategy = strategyResolver.Resolve(context);
        var rental = strategy.Calculate(context);

        // 2. DECORATOR: wrap the base price with every extra.
        IRentalPriceComponent price = new BaseRentalPrice(rental);
        var days = input.Period.ChargedDays;

        foreach (var requested in input.RequestedExtras)
        {
            var option = FindActive(input.ExtrasCatalog, requested.Type);
            if (option is null || requested.Type == ExtraType.YoungDriverFee)
            {
                return PricingErrors.ExtraNotAvailable(requested.Type);
            }

            price = RentalExtras.Wrap(price, requested.Type, ExtraCharge.From(option, requested.Quantity, days));
        }

        var pickupDate = DateOnly.FromDateTime(input.Period.PickupAt);
        var isYoungDriver = input.Customer.IsYoungDriver(pickupDate, input.Policy.YoungDriverMaxAge);
        if (isYoungDriver)
        {
            var fee = FindActive(input.ExtrasCatalog, ExtraType.YoungDriverFee);
            if (fee is null)
            {
                return PricingErrors.YoungDriverFeeNotConfigured;
            }

            price = new YoungDriverFee(price, ExtraCharge.From(fee, 1, days));
        }

        var lines = price.GetBreakdown().ToList();
        var subtotal = price.GetPrice();

        // 3. Promo code on the subtotal (rental + extras).
        var promoDiscount = 0m;
        if (!string.IsNullOrWhiteSpace(input.PromoCodeText))
        {
            if (input.Promo is null)
            {
                return PricingErrors.PromoNotFound(PromoCode.Normalize(input.PromoCodeText));
            }

            var usable = input.Promo.EnsureUsable(input.Today);
            if (usable.IsFailure)
            {
                return usable.Error;
            }

            promoDiscount = input.Promo.DiscountFor(subtotal);
            if (promoDiscount > 0)
            {
                var label = input.Promo.DiscountType == PromoDiscountType.Percent
                    ? $"Cod promo {input.Promo.Code} (−{input.Promo.Value:0.##}%)"
                    : $"Cod promo {input.Promo.Code}";
                lines.Add(new PriceLine(PriceLineKind.Promo, label, -promoDiscount));
            }
        }

        // 4. Deposit: shown in the breakdown, pre-authorised on the card, not part of the total.
        var deposit = Money.Round(input.Deposit);
        if (deposit > 0)
        {
            lines.Add(new PriceLine(PriceLineKind.Deposit, "Garanție (blocată pe card, nu se încasează)", deposit));
        }

        var extrasTotal = lines.Where(l => l.Kind == PriceLineKind.Extra).Sum(l => l.Amount);

        return new Quote(
            strategy.Name,
            input.Policy.Currency,
            days,
            input.Period.IsShortRental ? input.Period.ChargedHours : null,
            lines,
            rental.Amount,
            extrasTotal,
            subtotal,
            promoDiscount,
            subtotal - promoDiscount,
            deposit,
            isYoungDriver);
    }

    private static ExtraOption? FindActive(IEnumerable<ExtraOption> catalog, ExtraType type) =>
        catalog.FirstOrDefault(o => o.Type == type && o.IsActive);
}
