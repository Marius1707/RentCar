namespace RentCar.Modules.Pricing.Domain.Calculation.Strategies;

/// <summary>
/// STRATEGY pattern (spec §12, #11). One algorithm for the rental price (without extras).
/// <see cref="PricingStrategyResolver"/> picks and composes the strategies for a given rental.
/// </summary>
public interface IPricingStrategy
{
    /// <summary>Name shown in the quote, e.g. "Loyalty(Seasonal(DailyTiered))".</summary>
    string Name { get; }

    PriceResult Calculate(PricingContext context);
}

/// <summary>Rentals shorter than 24 h: started hours × hourly rate, capped at the daily rate.</summary>
public sealed class HourlyPricingStrategy : IPricingStrategy
{
    public string Name => "Hourly";

    public PriceResult Calculate(PricingContext context)
    {
        var hours = context.Period.ChargedHours;
        var hourly = context.Rates.HourlyRate;
        var daily = context.Rates.DailyRate;
        var byHour = Money.Round(hours * hourly);

        var line = byHour > daily
            ? new PriceLine(PriceLineKind.Base, $"{hours} h × {Money.Format(hourly)} (plafonat la tariful zilnic {Money.Format(daily)})", daily)
            : new PriceLine(PriceLineKind.Base, $"{hours} h × {Money.Format(hourly)}", byHour);

        return new PriceResult([line]);
    }
}

/// <summary>Daily rate × days, minus the company's degressive duration discount (default 0/10/20/30%).</summary>
public sealed class DailyTieredPricingStrategy : IPricingStrategy
{
    public string Name => "DailyTiered";

    public PriceResult Calculate(PricingContext context)
    {
        var days = context.Period.ChargedDays;
        var daily = context.Rates.DailyRate;
        var basePrice = Money.Round(days * daily);

        var result = new PriceResult([new PriceLine(PriceLineKind.Base, $"{days} zile × {Money.Format(daily)}", basePrice)]);

        var tier = context.Policy.TierFor(days);
        if (tier is { Percent: > 0 })
        {
            result = result.With(new PriceLine(
                PriceLineKind.DurationDiscount,
                $"Reducere durată {context.Policy.DescribeTier(tier)} (−{tier.Percent:0.##}%)",
                -Money.Percent(basePrice, tier.Percent)));
        }

        return result;
    }
}

/// <summary>
/// Applies seasons and the weekend surcharge on top of another strategy, day by day: each charged
/// date gets the average daily price of the inner result × the season % (highest matching season)
/// and, on Saturday/Sunday, × the weekend %.
/// </summary>
public sealed class SeasonalPricingStrategy(IPricingStrategy inner) : IPricingStrategy
{
    public string Name => $"Seasonal({inner.Name})";

    public PriceResult Calculate(PricingContext context)
    {
        var result = inner.Calculate(context);
        var dates = context.Period.ChargedDates; // a short rental has exactly one: the pickup date
        var perDay = result.Amount / dates.Count;

        var seasonDays = dates
            .Select(date => context.Seasons.Where(s => s.Covers(date)).MaxBy(s => s.Percent))
            .Where(season => season is not null && season.Percent != 0)
            .GroupBy(season => season!.Id);

        foreach (var group in seasonDays)
        {
            var season = group.First()!;
            var count = group.Count();
            result = result.With(new PriceLine(
                PriceLineKind.Season,
                $"Sezon „{season.Name}” {Money.FormatPercent(season.Percent)} × {count} {Days(count)}",
                Money.Percent(perDay * count, season.Percent)));
        }

        var weekendPercent = context.Policy.WeekendSurchargePercent;
        var weekendDays = dates.Count(d => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
        if (weekendPercent != 0 && weekendDays > 0)
        {
            result = result.With(new PriceLine(
                PriceLineKind.Weekend,
                $"Weekend {Money.FormatPercent(weekendPercent)} × {weekendDays} {Days(weekendDays)}",
                Money.Percent(perDay * weekendDays, weekendPercent)));
        }

        return result;
    }

    private static string Days(int count) => count == 1 ? "zi" : "zile";
}

/// <summary>
/// Corporate (B2B) customers: negotiated rate = daily rate × days − the company's negotiated discount.
/// Replaces the public tiers, seasons and loyalty — the contract price is fixed.
/// </summary>
public sealed class CorporatePricingStrategy : IPricingStrategy
{
    public string Name => "Corporate";

    public PriceResult Calculate(PricingContext context)
    {
        var days = context.Period.ChargedDays;
        var basePrice = Money.Round(days * context.Rates.DailyRate);
        var result = new PriceResult([new PriceLine(PriceLineKind.Base, $"{days} zile × {Money.Format(context.Rates.DailyRate)}", basePrice)]);

        var percent = context.Policy.CorporateDiscountPercent;
        return percent > 0
            ? result.With(new PriceLine(PriceLineKind.Corporate, $"Tarif negociat B2B (−{percent:0.##}%)", -Money.Percent(basePrice, percent)))
            : result;
    }
}

/// <summary>Loyalty discount (Bronze / Silver / Gold) applied to the result of another strategy.</summary>
public sealed class LoyaltyPricingStrategy(IPricingStrategy inner) : IPricingStrategy
{
    public string Name => $"Loyalty({inner.Name})";

    public PriceResult Calculate(PricingContext context)
    {
        var result = inner.Calculate(context);
        var tier = context.Customer.LoyaltyTier;
        var percent = context.Policy.LoyaltyDiscountPercent(tier);

        return percent > 0
            ? result.With(new PriceLine(PriceLineKind.Loyalty, $"Reducere fidelitate {tier} (−{percent:0.##}%)", -Money.Percent(result.Amount, percent)))
            : result;
    }
}

public interface IPricingStrategyResolver
{
    IPricingStrategy Resolve(PricingContext context);
}

/// <summary>
/// Chooses the strategy by duration and customer type:
/// <list type="bullet">
///   <item>corporate customer → Corporate (fixed negotiated price);</item>
///   <item>otherwise Hourly (&lt; 24 h) or DailyTiered, wrapped by Seasonal, then by Loyalty if the customer has a tier.</item>
/// </list>
/// </summary>
public sealed class PricingStrategyResolver : IPricingStrategyResolver
{
    public IPricingStrategy Resolve(PricingContext context)
    {
        if (context.Customer.IsCorporate)
        {
            return new CorporatePricingStrategy();
        }

        IPricingStrategy strategy = context.Period.IsShortRental
            ? new HourlyPricingStrategy()
            : new DailyTieredPricingStrategy();

        strategy = new SeasonalPricingStrategy(strategy);

        if (context.Customer.LoyaltyTier != LoyaltyTier.None)
        {
            strategy = new LoyaltyPricingStrategy(strategy);
        }

        return strategy;
    }
}
