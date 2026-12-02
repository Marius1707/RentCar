using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Modules.Pricing.Domain.Calculation.Strategies;
using RentCar.Modules.Pricing.Domain.Configuration;

namespace RentCar.Tests.Pricing;

internal static class PricingTestData
{
    public static readonly Guid PartnerId = Guid.Parse("0193a1b2-0000-7000-8000-000000000001");

    /// <summary>Monday 2 March 2026, 10:00 — no weekend, no season.</summary>
    public static readonly DateTime Monday = new(2026, 3, 2, 10, 0, 0);

    /// <summary>Monday 6 July 2026, 10:00 — inside the summer season used by the tests.</summary>
    public static readonly DateTime SummerMonday = new(2026, 7, 6, 10, 0, 0);

    public static readonly DateOnly Today = new(2026, 2, 15);

    public static readonly RentalRates Rates = new(HourlyRate: 50m, DailyRate: 400m);

    public static RentalPeriod Days(DateTime from, int days) => new(from, from.AddDays(days));

    public static RentalPeriod Hours(DateTime from, double hours) => new(from, from.AddHours(hours));

    public static PricingContext Context(
        RentalPeriod period,
        PricingPolicy? policy = null,
        IReadOnlyList<Season>? seasons = null,
        CustomerProfile? customer = null,
        RentalRates? rates = null) =>
        new(period, rates ?? Rates, policy ?? PricingPolicy.CreateDefault(PartnerId), seasons ?? [], customer ?? CustomerProfile.Anonymous);

    public static PricingPolicy Policy(decimal weekend = 0m, decimal corporate = 0m, int youngDriverMaxAge = 25)
    {
        var policy = PricingPolicy.CreateDefault(PartnerId);
        policy.Update("MDL", policy.DurationTiers, weekend, corporate, 3m, 5m, 10m, youngDriverMaxAge);
        return policy;
    }

    public static Season Summer(decimal percent = 15m) =>
        Season.Create(PartnerId, "Vară", new DateOnly(2026, 6, 1), new DateOnly(2026, 8, 31), percent);

    public static ExtraOption Extra(ExtraType type, decimal price, ExtraPriceType priceType = ExtraPriceType.PerDay, bool active = true) =>
        ExtraOption.Create(PartnerId, type, type.ToString(), priceType, price, active);

    public static IReadOnlyList<ExtraOption> Catalog() =>
    [
        Extra(ExtraType.ChildSeat, 30m),
        Extra(ExtraType.Gps, 25m),
        Extra(ExtraType.AdditionalDriver, 40m),
        Extra(ExtraType.FullInsurance, 120m),
        Extra(ExtraType.UnlimitedKm, 60m),
        Extra(ExtraType.OneWayDropOff, 500m, ExtraPriceType.PerRental),
        Extra(ExtraType.AddressDelivery, 200m, ExtraPriceType.PerRental),
        Extra(ExtraType.WinterEquipment, 35m),
        Extra(ExtraType.RoofRack, 45m),
        Extra(ExtraType.WifiHotspot, 20m),
        Extra(ExtraType.CrossBorderPermit, 300m, ExtraPriceType.PerRental),
        Extra(ExtraType.YoungDriverFee, 75m)
    ];

    public static QuoteInput Input(
        RentalPeriod period,
        IReadOnlyList<RequestedExtra>? extras = null,
        CustomerProfile? customer = null,
        string? promoText = null,
        PromoCode? promo = null,
        IReadOnlyCollection<ExtraOption>? catalog = null,
        PricingPolicy? policy = null,
        decimal deposit = 1000m,
        RentalRates? rates = null) =>
        new(
            period,
            rates ?? Rates,
            deposit,
            policy ?? PricingPolicy.CreateDefault(PartnerId),
            [],
            catalog ?? Catalog(),
            extras ?? [],
            customer ?? CustomerProfile.Anonymous,
            promoText ?? promo?.Code,
            promo,
            Today);

    public static QuoteCalculator Calculator() => new(new PricingStrategyResolver());

    /// <summary>Date of birth of someone who is exactly <paramref name="years"/> on <paramref name="onDate"/>.</summary>
    public static DateOnly BornYearsBefore(DateTime onDate, int years) => DateOnly.FromDateTime(onDate).AddYears(-years);
}
