using RentCar.Shared.Domain;

namespace RentCar.Modules.Pricing.Domain.Configuration;

/// <summary>Discount applied from <see cref="MinDays"/> rental days upwards.</summary>
public sealed class DurationDiscountTier
{
    private DurationDiscountTier()
    {
        // EF Core
    }

    public DurationDiscountTier(int minDays, decimal percent)
    {
        MinDays = minDays;
        Percent = percent;
    }

    public int MinDays { get; private set; }

    public decimal Percent { get; private set; }
}

/// <summary>
/// Pricing settings of one company (spec §4): degressive duration tiers, weekend surcharge,
/// negotiated B2B discount, loyalty discounts, young-driver age limit. A company without a stored
/// policy uses <see cref="CreateDefault"/>.
/// </summary>
public sealed class PricingPolicy : AggregateRoot
{
    public const string DefaultCurrency = "MDL";
    public const int DefaultYoungDriverMaxAge = 25;

    private List<DurationDiscountTier> _durationTiers = [];

    private PricingPolicy()
    {
        // EF Core
    }

    private PricingPolicy(Guid partnerId)
    {
        PartnerId = partnerId;
    }

    public Guid PartnerId { get; private set; }

    public string Currency { get; private set; } = DefaultCurrency;

    /// <summary>Ordered by <see cref="DurationDiscountTier.MinDays"/>.</summary>
    public IReadOnlyList<DurationDiscountTier> DurationTiers => _durationTiers;

    /// <summary>Added for each Saturday / Sunday of the rental.</summary>
    public decimal WeekendSurchargePercent { get; private set; }

    /// <summary>Negotiated discount for corporate (B2B) customers.</summary>
    public decimal CorporateDiscountPercent { get; private set; }

    public decimal BronzeDiscountPercent { get; private set; }

    public decimal SilverDiscountPercent { get; private set; }

    public decimal GoldDiscountPercent { get; private set; }

    /// <summary>Drivers younger than this pay the young-driver fee automatically.</summary>
    public int YoungDriverMaxAge { get; private set; } = DefaultYoungDriverMaxAge;

    /// <summary>Spec defaults: 1–2 days 0%, 3–6 days −10%, 7–13 days −20%, 14+ days −30%.</summary>
    public static PricingPolicy CreateDefault(Guid partnerId)
    {
        var policy = new PricingPolicy(partnerId);
        policy.Update(
            DefaultCurrency,
            [new(1, 0m), new(3, 10m), new(7, 20m), new(14, 30m)],
            weekendSurchargePercent: 0m,
            corporateDiscountPercent: 0m,
            bronze: 3m,
            silver: 5m,
            gold: 10m,
            youngDriverMaxAge: DefaultYoungDriverMaxAge);
        return policy;
    }

    public void Update(
        string currency,
        IEnumerable<DurationDiscountTier> durationTiers,
        decimal weekendSurchargePercent,
        decimal corporateDiscountPercent,
        decimal bronze,
        decimal silver,
        decimal gold,
        int youngDriverMaxAge)
    {
        Currency = currency.Trim().ToUpperInvariant();
        _durationTiers = durationTiers.OrderBy(t => t.MinDays).ToList();
        WeekendSurchargePercent = weekendSurchargePercent;
        CorporateDiscountPercent = corporateDiscountPercent;
        BronzeDiscountPercent = bronze;
        SilverDiscountPercent = silver;
        GoldDiscountPercent = gold;
        YoungDriverMaxAge = youngDriverMaxAge;
    }

    /// <summary>The tier that applies to <paramref name="days"/>, or null if none.</summary>
    public DurationDiscountTier? TierFor(int days) =>
        _durationTiers.Where(t => t.MinDays <= days).MaxBy(t => t.MinDays);

    /// <summary>Human-readable range of a tier, e.g. "3–6 days" or "14+ days".</summary>
    public string DescribeTier(DurationDiscountTier tier)
    {
        var next = _durationTiers.FirstOrDefault(t => t.MinDays > tier.MinDays);
        return next is null ? $"{tier.MinDays}+ zile" : $"{tier.MinDays}–{next.MinDays - 1} zile";
    }

    public decimal LoyaltyDiscountPercent(LoyaltyTier tier) => tier switch
    {
        LoyaltyTier.Bronze => BronzeDiscountPercent,
        LoyaltyTier.Silver => SilverDiscountPercent,
        LoyaltyTier.Gold => GoldDiscountPercent,
        _ => 0m
    };
}
