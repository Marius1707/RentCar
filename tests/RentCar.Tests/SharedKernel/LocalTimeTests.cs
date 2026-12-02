using Microsoft.Extensions.Options;
using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Modules.Pricing.Domain.Calculation.Strategies;
using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Time;

namespace RentCar.Tests.SharedKernel;

/// <summary>Weekends and seasons follow the Chisinau calendar, while the database keeps UTC.</summary>
public sealed class LocalTimeTests
{
    private static readonly TimeZoneInfo Chisinau = TimeZoneInfo.FindSystemTimeZoneById("Europe/Chisinau");
    private static readonly Guid PartnerId = Guid.NewGuid();

    private static PricingPolicy WeekendPolicy()
    {
        var policy = PricingPolicy.CreateDefault(PartnerId);
        policy.Update("MDL", policy.DurationTiers, weekendSurchargePercent: 10m, 0, 3, 5, 10, 25);
        return policy;
    }

    private static PriceResult Price(RentalPeriod period, IReadOnlyList<Season>? seasons = null) =>
        new SeasonalPricingStrategy(new DailyTieredPricingStrategy())
            .Calculate(new PricingContext(period, new RentalRates(50m, 400m), WeekendPolicy(), seasons ?? [], CustomerProfile.Anonymous));

    [Fact]
    public void Clock_converts_between_utc_and_chisinau_time()
    {
        var clock = new SystemClock(new TestTimeProvider(new DateTimeOffset(2026, 7, 10, 21, 30, 0, TimeSpan.Zero)), Options.Create(new ClockOptions()));

        Assert.Equal(new DateTime(2026, 7, 11, 0, 30, 0), clock.ToLocal(clock.UtcNow));            // summer: UTC+3
        Assert.Equal(new DateOnly(2026, 7, 11), clock.Today);                                         // already Saturday locally
        Assert.Equal(new DateTime(2026, 1, 9, 22, 0, 0, DateTimeKind.Utc), clock.ToUtc(new DateTime(2026, 1, 10, 0, 0, 0))); // winter: UTC+2
    }

    [Fact]
    public void Friday_night_in_utc_is_already_saturday_in_chisinau_so_the_weekend_surcharge_applies()
    {
        var pickupUtc = new DateTime(2026, 7, 10, 21, 30, 0, DateTimeKind.Utc); // Fri 21:30 UTC = Sat 00:30 local

        var local = Price(RentalPeriod.FromUtc(pickupUtc, pickupUtc.AddDays(1), Chisinau));
        var naiveUtc = Price(new RentalPeriod(pickupUtc, pickupUtc.AddDays(1)));

        Assert.Equal(40m, local.Lines.Single(l => l.Kind == PriceLineKind.Weekend).Amount);
        Assert.DoesNotContain(naiveUtc.Lines, l => l.Kind == PriceLineKind.Weekend);
    }

    [Fact]
    public void Winter_offset_is_two_hours()
    {
        var pickupUtc = new DateTime(2026, 1, 9, 22, 30, 0, DateTimeKind.Utc); // Fri 22:30 UTC = Sat 00:30 local (UTC+2)

        var period = RentalPeriod.FromUtc(pickupUtc, pickupUtc.AddDays(2), Chisinau);

        Assert.Equal([new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 11)], period.ChargedDates);
        Assert.Equal(80m, Price(period).Lines.Single(l => l.Kind == PriceLineKind.Weekend).Amount);
    }

    [Fact]
    public void Season_starting_at_local_midnight_counts_a_pickup_late_the_previous_utc_day()
    {
        var summer = Season.Create(PartnerId, "Vară", new DateOnly(2026, 6, 1), new DateOnly(2026, 8, 31), 15m);
        var pickupUtc = new DateTime(2026, 5, 31, 22, 0, 0, DateTimeKind.Utc); // 1 June 01:00 local

        var result = Price(RentalPeriod.FromUtc(pickupUtc, pickupUtc.AddDays(3), Chisinau), [summer]);

        Assert.Equal(162m, result.Lines.Single(l => l.Kind == PriceLineKind.Season).Amount); // all 3 days in season
    }

    [Fact]
    public void Duration_comes_from_utc_across_the_spring_dst_change()
    {
        // Moldova moves clocks forward on 29 March 2026: Sat 10:00 → Sun 10:00 local is only 23 real hours.
        var pickupUtc = new DateTime(2026, 3, 28, 8, 0, 0, DateTimeKind.Utc);  // 10:00 local (UTC+2)
        var returnUtc = new DateTime(2026, 3, 29, 7, 0, 0, DateTimeKind.Utc);  // 10:00 local (UTC+3)

        var period = RentalPeriod.FromUtc(pickupUtc, returnUtc, Chisinau);

        Assert.Equal(period.PickupAt.TimeOfDay, period.ReturnAt.TimeOfDay);
        Assert.Equal(TimeSpan.FromHours(23), period.Duration);
        Assert.True(period.IsShortRental);
    }
}
