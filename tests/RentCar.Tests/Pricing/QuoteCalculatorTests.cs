using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Modules.Pricing.Domain.Configuration;
using static RentCar.Tests.Pricing.PricingTestData;

namespace RentCar.Tests.Pricing;

public sealed class QuoteCalculatorTests
{
    // ---- Full quote ----

    [Fact]
    public void Quote_combines_strategy_extras_promo_and_deposit()
    {
        var promo = PromoCode.Create(PartnerId, "spring10", PromoDiscountType.Percent, 10m, Today.AddDays(-1), Today.AddDays(30), null, true);
        var input = Input(
            Days(Monday, 3),
            extras: [new RequestedExtra(ExtraType.Gps), new RequestedExtra(ExtraType.ChildSeat, 2), new RequestedExtra(ExtraType.OneWayDropOff)],
            promo: promo,
            deposit: 1500m);

        var quote = Calculator().Calculate(input).Value;

        Assert.Equal("Seasonal(DailyTiered)", quote.Strategy);
        Assert.Equal(1080m, quote.RentalPrice);             // 1200 − 10%
        Assert.Equal(75m + 180m + 500m, quote.ExtrasTotal); // GPS 3×25, 2 seats 2×3×30, one-way 500
        Assert.Equal(1835m, quote.Subtotal);
        Assert.Equal(183.50m, quote.PromoDiscount);
        Assert.Equal(1651.50m, quote.Total);
        Assert.Equal(1500m, quote.Deposit);
        Assert.Equal("MDL", quote.Currency);
    }

    [Fact]
    public void Every_line_has_a_description_and_the_total_is_the_sum_of_the_lines_without_the_deposit()
    {
        var promo = PromoCode.Create(PartnerId, "X", PromoDiscountType.FixedAmount, 99.99m, Today, Today, null, true);
        var quote = Calculator().Calculate(Input(
            Days(SummerMonday.AddDays(4), 9),
            extras: [new RequestedExtra(ExtraType.FullInsurance), new RequestedExtra(ExtraType.WifiHotspot)],
            customer: new CustomerProfile(LoyaltyTier: LoyaltyTier.Silver),
            promo: promo,
            policy: Policy(weekend: 7.5m))).Value;

        Assert.All(quote.Lines, l => Assert.False(string.IsNullOrWhiteSpace(l.Description)));
        Assert.Equal(quote.Total, quote.Lines.Where(l => l.Kind != PriceLineKind.Deposit).Sum(l => l.Amount));
        Assert.Equal(quote.Deposit, quote.Lines.Single(l => l.Kind == PriceLineKind.Deposit).Amount);
    }

    [Fact]
    public void Extra_not_in_the_catalogue_or_inactive_is_rejected()
    {
        var catalog = new[] { Extra(ExtraType.Gps, 25m, active: false) };

        var missing = Calculator().Calculate(Input(Days(Monday, 2), [new RequestedExtra(ExtraType.ChildSeat)], catalog: catalog));
        var inactive = Calculator().Calculate(Input(Days(Monday, 2), [new RequestedExtra(ExtraType.Gps)], catalog: catalog));

        Assert.Equal("Pricing.Extra.NotAvailable", missing.Error.Code);
        Assert.Equal("Pricing.Extra.NotAvailable", inactive.Error.Code);
    }

    // ---- Young driver fee ----

    [Theory]
    [InlineData(19, true)]
    [InlineData(24, true)]
    [InlineData(25, false)]
    [InlineData(40, false)]
    public void Young_driver_fee_is_added_automatically_under_25(int age, bool expected)
    {
        var customer = new CustomerProfile(BornYearsBefore(Monday, age));

        var quote = Calculator().Calculate(Input(Days(Monday, 3), customer: customer)).Value;

        Assert.Equal(expected, quote.YoungDriverFeeApplied);
        Assert.Equal(expected ? 225m : 0m, quote.ExtrasTotal); // 3 days × 75
    }

    [Fact]
    public void Young_driver_age_is_computed_on_the_pickup_date()
    {
        // Turns 25 the day after pickup → still 24 at pickup.
        var customer = new CustomerProfile(BornYearsBefore(Monday, 25).AddDays(1));

        Assert.True(Calculator().Calculate(Input(Days(Monday, 3), customer: customer)).Value.YoungDriverFeeApplied);
    }

    [Fact]
    public void Young_driver_age_limit_is_configurable_per_company()
    {
        var customer = new CustomerProfile(BornYearsBefore(Monday, 22));

        var quote = Calculator().Calculate(Input(Days(Monday, 3), customer: customer, policy: Policy(youngDriverMaxAge: 21))).Value;

        Assert.False(quote.YoungDriverFeeApplied);
    }

    [Fact]
    public void Young_driver_fee_cannot_be_skipped_when_the_company_has_not_configured_it()
    {
        var catalog = Catalog().Where(e => e.Type != ExtraType.YoungDriverFee).ToList();

        var result = Calculator().Calculate(Input(Days(Monday, 3), customer: new CustomerProfile(BornYearsBefore(Monday, 20)), catalog: catalog));

        Assert.Equal("Pricing.YoungDriverFee.NotConfigured", result.Error.Code);
    }

    [Fact]
    public void Young_driver_fee_cannot_be_requested_manually()
    {
        var result = Calculator().Calculate(Input(Days(Monday, 3), [new RequestedExtra(ExtraType.YoungDriverFee)]));

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void Without_a_date_of_birth_no_young_driver_fee_is_added()
    {
        Assert.False(Calculator().Calculate(Input(Days(Monday, 3))).Value.YoungDriverFeeApplied);
    }

    // ---- Promo codes ----

    [Fact]
    public void Expired_promo_code_is_rejected()
    {
        var promo = PromoCode.Create(PartnerId, "OLD", PromoDiscountType.Percent, 10m, Today.AddMonths(-2), Today.AddDays(-1), null, true);

        Assert.Equal("Pricing.Promo.Expired", Calculator().Calculate(Input(Days(Monday, 3), promo: promo)).Error.Code);
    }

    [Fact]
    public void Promo_code_is_valid_on_its_last_day()
    {
        var promo = PromoCode.Create(PartnerId, "LAST", PromoDiscountType.Percent, 10m, Today.AddMonths(-1), Today, null, true);

        Assert.True(Calculator().Calculate(Input(Days(Monday, 3), promo: promo)).IsSuccess);
    }

    [Fact]
    public void Promo_code_not_yet_valid_is_rejected()
    {
        var promo = PromoCode.Create(PartnerId, "SOON", PromoDiscountType.Percent, 10m, Today.AddDays(1), Today.AddDays(30), null, true);

        Assert.Equal("Pricing.Promo.NotYetValid", Calculator().Calculate(Input(Days(Monday, 3), promo: promo)).Error.Code);
    }

    [Fact]
    public void Exhausted_promo_code_is_rejected()
    {
        var promo = PromoCode.Create(PartnerId, "ONCE", PromoDiscountType.Percent, 10m, Today, Today.AddDays(30), maxUses: 1, true);
        Assert.True(promo.RegisterUse(Today).IsSuccess);

        Assert.Equal("Pricing.Promo.Exhausted", Calculator().Calculate(Input(Days(Monday, 3), promo: promo)).Error.Code);
        Assert.Equal("Pricing.Promo.Exhausted", promo.RegisterUse(Today).Error.Code);
        Assert.Equal(1, promo.UsedCount);
    }

    [Fact]
    public void Inactive_or_unknown_promo_code_is_rejected()
    {
        var inactive = PromoCode.Create(PartnerId, "OFF", PromoDiscountType.Percent, 10m, Today, Today.AddDays(30), null, isActive: false);

        Assert.Equal("Pricing.Promo.Inactive", Calculator().Calculate(Input(Days(Monday, 3), promo: inactive)).Error.Code);
        Assert.Equal("Pricing.Promo.NotFound", Calculator().Calculate(Input(Days(Monday, 3), promoText: "nope")).Error.Code);
    }

    [Fact]
    public void Fixed_amount_promo_never_makes_the_total_negative()
    {
        var promo = PromoCode.Create(PartnerId, "BIG", PromoDiscountType.FixedAmount, 5000m, Today, Today.AddDays(30), null, true);

        var quote = Calculator().Calculate(Input(Hours(Monday, 2), promo: promo)).Value;

        Assert.Equal(100m, quote.PromoDiscount);
        Assert.Equal(0m, quote.Total);
    }

    [Fact]
    public void Promo_code_matching_is_case_insensitive()
    {
        var promo = PromoCode.Create(PartnerId, "Summer-26", PromoDiscountType.Percent, 5m, Today, Today.AddDays(30), null, true);

        Assert.Equal("SUMMER-26", promo.Code);
        Assert.Equal("SUMMER-26", PromoCode.Normalize(" summer-26 "));
    }
}
