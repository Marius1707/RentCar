using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Modules.Pricing.Domain.Calculation.Strategies;
using RentCar.Modules.Pricing.Domain.Configuration;
using static RentCar.Tests.Pricing.PricingTestData;

namespace RentCar.Tests.Pricing;

public sealed class MoneyRoundingTests
{
    [Theory]
    [InlineData("0.005", "0.01")]
    [InlineData("0.004", "0.00")]
    [InlineData("2.675", "2.68")]    // exact in decimal (a double would give 2.67)
    [InlineData("-0.005", "-0.01")]  // away from zero, not banker's rounding
    [InlineData("10.125", "10.13")]
    [InlineData("10.135", "10.14")]
    public void Round_uses_two_decimals_half_away_from_zero(string value, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            Money.Round(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Discount_lines_are_rounded_and_the_total_is_their_exact_sum()
    {
        var result = new DailyTieredPricingStrategy().Calculate(Context(Days(Monday, 3), rates: new RentalRates(5m, 33.33m)));

        Assert.Equal(99.99m, result.Lines[0].Amount);
        Assert.Equal(-10.00m, result.Lines[1].Amount); // −9.999 → −10.00
        Assert.Equal(89.99m, result.Amount);
    }

    [Fact]
    public void Season_on_an_uneven_daily_price_is_rounded_to_cents()
    {
        var result = new SeasonalPricingStrategy(new DailyTieredPricingStrategy())
            .Calculate(Context(Days(SummerMonday, 3), seasons: [Summer(7m)], rates: new RentalRates(5m, 33.33m)));

        var season = result.Lines.Single(l => l.Kind == PriceLineKind.Season).Amount;
        Assert.Equal(6.30m, season); // 89.99 × 7% = 6.2993
        Assert.Equal(96.29m, result.Amount);
    }

    [Fact]
    public void Percent_promo_is_rounded_to_cents()
    {
        var promo = PromoCode.Create(PartnerId, "P", PromoDiscountType.Percent, 12.5m, Today, Today, null, true);

        Assert.Equal(12.50m, promo.DiscountFor(99.99m)); // 12.49875 → 12.50
    }

    [Fact]
    public void All_amounts_in_a_complex_quote_have_at_most_two_decimals()
    {
        var promo = PromoCode.Create(PartnerId, "ODD", PromoDiscountType.Percent, 3.33m, Today, Today, null, true);
        var policy = Policy(weekend: 7.77m);
        var catalog = Catalog().Select(e => Extra(e.Type, 13.37m, e.PriceType)).ToList();

        var quote = Calculator().Calculate(Input(
            new RentalPeriod(Monday.AddDays(4), Monday.AddDays(15).AddHours(5)), // 11 days + 5 h → 12 charged days
            extras: [new RequestedExtra(ExtraType.Gps), new RequestedExtra(ExtraType.AddressDelivery, 3)],
            customer: new CustomerProfile(BornYearsBefore(Monday, 23), LoyaltyTier.Bronze),
            promo: promo,
            catalog: catalog,
            policy: policy,
            deposit: 1234.565m,
            rates: new RentalRates(7.77m, 123.45m))).Value;

        Assert.All(quote.Lines, l => Assert.Equal(l.Amount, Math.Round(l.Amount, 2)));
        Assert.Equal(1234.57m, quote.Deposit);
        Assert.Equal(quote.Total, quote.Lines.Where(l => l.Kind != PriceLineKind.Deposit).Sum(l => l.Amount));
        Assert.Equal(quote.Total, Math.Round(quote.Total, 2));
    }
}
