using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Modules.Pricing.Domain.Calculation.Strategies;
using RentCar.Modules.Pricing.Domain.Configuration;
using static RentCar.Tests.Pricing.PricingTestData;

namespace RentCar.Tests.Pricing;

public sealed class PricingStrategyTests
{
    // ---- Hourly ----

    [Theory]
    [InlineData(1, 50)]
    [InlineData(5, 250)]
    [InlineData(4.2, 250)]   // started hours are charged: 4h12 → 5 h
    [InlineData(8, 400)]     // exactly the daily rate
    [InlineData(10, 400)]    // 500 by the hour → capped at the daily rate
    [InlineData(23.5, 400)]
    public void Hourly_charges_started_hours_capped_at_the_daily_rate(double hours, decimal expected)
    {
        var result = new HourlyPricingStrategy().Calculate(Context(Hours(Monday, hours)));

        Assert.Equal(expected, result.Amount);
        Assert.Equal(PriceLineKind.Base, Assert.Single(result.Lines).Kind);
    }

    // ---- Daily, degressive ----

    [Theory]
    [InlineData(1, 400, 0)]
    [InlineData(2, 800, 0)]
    [InlineData(3, 1200, -120)]    // 3–6 days −10%
    [InlineData(6, 2400, -240)]
    [InlineData(7, 2800, -560)]    // 7–13 days −20%
    [InlineData(13, 5200, -1040)]
    [InlineData(14, 5600, -1680)]  // 14+ days −30%
    [InlineData(30, 12000, -3600)]
    public void DailyTiered_applies_the_default_duration_tiers(int days, decimal basePrice, decimal discount)
    {
        var result = new DailyTieredPricingStrategy().Calculate(Context(Days(Monday, days)));

        Assert.Equal(basePrice, result.Lines.Single(l => l.Kind == PriceLineKind.Base).Amount);
        Assert.Equal(discount, result.Lines.Where(l => l.Kind == PriceLineKind.DurationDiscount).Sum(l => l.Amount));
        Assert.Equal(basePrice + discount, result.Amount);
    }

    [Fact]
    public void DailyTiered_counts_every_started_24h_period()
    {
        var period = new RentalPeriod(Monday, Monday.AddDays(2).AddMinutes(1));

        var result = new DailyTieredPricingStrategy().Calculate(Context(period));

        Assert.Equal(3, period.ChargedDays);
        Assert.Equal(1080m, result.Amount);
    }

    [Fact]
    public void DailyTiered_uses_the_company_tiers()
    {
        var policy = PricingPolicy.CreateDefault(PartnerId);
        policy.Update("MDL", [new(1, 0m), new(2, 5m)], 0, 0, 0, 0, 0, 25);

        var result = new DailyTieredPricingStrategy().Calculate(Context(Days(Monday, 2), policy));

        Assert.Equal(760m, result.Amount); // 800 − 5%
        Assert.Contains("2+ zile", result.Lines[1].Description);
    }

    // ---- Seasonal (season + weekend over another strategy) ----

    [Fact]
    public void Seasonal_adds_the_season_percent_for_each_day_in_the_season()
    {
        var strategy = new SeasonalPricingStrategy(new DailyTieredPricingStrategy());

        var result = strategy.Calculate(Context(Days(SummerMonday, 3), seasons: [Summer(15m)]));

        // 3 days: 1200 − 10% = 1080 → 360/day; +15% × 3 days = 162
        Assert.Equal(162m, result.Lines.Single(l => l.Kind == PriceLineKind.Season).Amount);
        Assert.Equal(1242m, result.Amount);
    }

    [Fact]
    public void Seasonal_only_charges_the_days_inside_the_season()
    {
        var season = Season.Create(PartnerId, "Sărbători", new DateOnly(2026, 3, 4), new DateOnly(2026, 3, 10), 20m);
        var strategy = new SeasonalPricingStrategy(new DailyTieredPricingStrategy());

        var result = strategy.Calculate(Context(Days(Monday, 3), seasons: [season])); // Mon 2, Tue 3, Wed 4

        var line = result.Lines.Single(l => l.Kind == PriceLineKind.Season);
        Assert.Equal(72m, line.Amount); // 360 × 20% × 1 day
        Assert.Contains("× 1 zi", line.Description);
    }

    [Fact]
    public void Seasonal_uses_the_highest_season_when_seasons_overlap()
    {
        var low = Season.Create(PartnerId, "Vară", new DateOnly(2026, 6, 1), new DateOnly(2026, 8, 31), 10m);
        var high = Season.Create(PartnerId, "Festival", new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), 25m);

        var result = new SeasonalPricingStrategy(new DailyTieredPricingStrategy())
            .Calculate(Context(Days(SummerMonday, 3), seasons: [low, high]));

        var line = Assert.Single(result.Lines, l => l.Kind == PriceLineKind.Season);
        Assert.Contains("Festival", line.Description);
        Assert.Equal(270m, line.Amount);
    }

    [Fact]
    public void Seasonal_adds_the_weekend_surcharge_for_saturday_and_sunday()
    {
        var friday = Monday.AddDays(4); // Fri 6 March
        var strategy = new SeasonalPricingStrategy(new DailyTieredPricingStrategy());

        var result = strategy.Calculate(Context(Days(friday, 3), Policy(weekend: 10m))); // Fri, Sat, Sun

        var weekend = result.Lines.Single(l => l.Kind == PriceLineKind.Weekend);
        Assert.Equal(72m, weekend.Amount); // 360 × 10% × 2 days
        Assert.Equal(1152m, result.Amount);
    }

    [Fact]
    public void Seasonal_without_season_or_weekend_changes_nothing()
    {
        var inner = new DailyTieredPricingStrategy().Calculate(Context(Days(Monday, 3)));
        var seasonal = new SeasonalPricingStrategy(new DailyTieredPricingStrategy()).Calculate(Context(Days(Monday, 3), Policy(weekend: 10m)));

        Assert.Equal(inner.Amount, seasonal.Amount);
        Assert.Equal(inner.Lines.Count, seasonal.Lines.Count);
    }

    [Fact]
    public void Seasonal_also_wraps_the_hourly_strategy()
    {
        var result = new SeasonalPricingStrategy(new HourlyPricingStrategy())
            .Calculate(Context(Hours(SummerMonday, 4), seasons: [Summer(20m)]));

        Assert.Equal(240m, result.Amount); // 200 + 20%
    }

    // ---- Corporate ----

    [Fact]
    public void Corporate_applies_the_negotiated_discount_instead_of_the_public_tiers()
    {
        var result = new CorporatePricingStrategy().Calculate(Context(Days(Monday, 5), Policy(corporate: 15m)));

        Assert.Equal(2000m, result.Lines.Single(l => l.Kind == PriceLineKind.Base).Amount);
        Assert.Equal(-300m, result.Lines.Single(l => l.Kind == PriceLineKind.Corporate).Amount);
        Assert.DoesNotContain(result.Lines, l => l.Kind == PriceLineKind.DurationDiscount);
        Assert.Equal(1700m, result.Amount);
    }

    [Fact]
    public void Corporate_short_rental_is_charged_one_day()
    {
        var result = new CorporatePricingStrategy().Calculate(Context(Hours(Monday, 3), Policy(corporate: 10m)));

        Assert.Equal(360m, result.Amount);
    }

    // ---- Loyalty ----

    [Theory]
    [InlineData(LoyaltyTier.Bronze, -32.40)]  // 3% of 1080
    [InlineData(LoyaltyTier.Silver, -54.00)]  // 5%
    [InlineData(LoyaltyTier.Gold, -108.00)]   // 10%
    public void Loyalty_discounts_the_inner_result_by_tier(LoyaltyTier tier, decimal expected)
    {
        var strategy = new LoyaltyPricingStrategy(new DailyTieredPricingStrategy());

        var result = strategy.Calculate(Context(Days(Monday, 3), customer: new CustomerProfile(LoyaltyTier: tier)));

        Assert.Equal(expected, result.Lines.Single(l => l.Kind == PriceLineKind.Loyalty).Amount);
        Assert.Equal(1080m + expected, result.Amount);
    }

    [Fact]
    public void Loyalty_discount_is_applied_after_the_season()
    {
        var strategy = new LoyaltyPricingStrategy(new SeasonalPricingStrategy(new DailyTieredPricingStrategy()));

        var result = strategy.Calculate(Context(Days(SummerMonday, 3), seasons: [Summer(15m)],
            customer: new CustomerProfile(LoyaltyTier: LoyaltyTier.Gold)));

        Assert.Equal(-124.20m, result.Lines.Single(l => l.Kind == PriceLineKind.Loyalty).Amount); // 10% of 1242
    }

    // ---- Resolver ----

    [Theory]
    [InlineData(5, LoyaltyTier.None, false, "Seasonal(Hourly)")]
    [InlineData(48, LoyaltyTier.None, false, "Seasonal(DailyTiered)")]
    [InlineData(24, LoyaltyTier.None, false, "Seasonal(DailyTiered)")]
    [InlineData(5, LoyaltyTier.Gold, false, "Loyalty(Seasonal(Hourly))")]
    [InlineData(72, LoyaltyTier.Silver, false, "Loyalty(Seasonal(DailyTiered))")]
    [InlineData(72, LoyaltyTier.Gold, true, "Corporate")]
    [InlineData(5, LoyaltyTier.None, true, "Corporate")]
    public void Resolver_picks_the_strategy_by_duration_and_customer_type(double hours, LoyaltyTier tier, bool corporate, string expected)
    {
        var context = Context(Hours(Monday, hours), customer: new CustomerProfile(LoyaltyTier: tier, IsCorporate: corporate));

        Assert.Equal(expected, new PricingStrategyResolver().Resolve(context).Name);
    }
}
