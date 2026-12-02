using RentCar.Modules.Pricing.Domain.Configuration;

namespace RentCar.Modules.Pricing.Domain.Calculation;

/// <summary>All amounts are decimal, rounded to 2 decimals, half away from zero (0.005 → 0.01).</summary>
public static class Money
{
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary><paramref name="percent"/>% of <paramref name="amount"/>, rounded.</summary>
    public static decimal Percent(decimal amount, decimal percent) => Round(amount * percent / 100m);

    public static string Format(decimal amount) => amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public static string FormatPercent(decimal percent) =>
        (percent > 0 ? "+" : string.Empty) + percent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "%";
}

public enum PriceLineKind
{
    Base,
    DurationDiscount,
    Season,
    Weekend,
    Corporate,
    Loyalty,
    Extra,
    Promo,
    Deposit
}

/// <summary>One line of the price breakdown. Amount is already rounded; negative for discounts.</summary>
/// <param name="Extra">The extra of an Extra line (decorators set it); used by Booking / Reporting to attribute revenue per extra.</param>
public sealed record PriceLine(PriceLineKind Kind, string Description, decimal Amount, ExtraType? Extra = null);

/// <summary>Result of a pricing strategy. The amount is always the exact sum of the (rounded) lines.</summary>
public sealed record PriceResult(IReadOnlyList<PriceLine> Lines)
{
    public decimal Amount => Lines.Sum(l => l.Amount);

    public PriceResult With(PriceLine line) => new([.. Lines, line]);
}

/// <summary>
/// Rental interval. Under 24 h it is an hourly rental; otherwise it is charged per started 24 h period.
/// Times are local to the pickup location.
/// </summary>
public sealed record RentalPeriod
{
    private readonly TimeSpan? _elapsed;

    /// <param name="pickupAt">Local time at the pickup location (weekends and seasons use its calendar date).</param>
    /// <param name="returnAt">Local time.</param>
    /// <param name="elapsed">Real duration, when known from UTC instants (differs from the local difference across a DST change).</param>
    public RentalPeriod(DateTime pickupAt, DateTime returnAt, TimeSpan? elapsed = null)
    {
        if (returnAt <= pickupAt && (elapsed ?? TimeSpan.Zero) <= TimeSpan.Zero)
        {
            throw new ArgumentException("Return must be after pickup.", nameof(returnAt));
        }

        PickupAt = pickupAt;
        ReturnAt = returnAt;
        _elapsed = elapsed;
    }

    /// <summary>Builds the period from UTC instants: calendar in the given time zone, duration from UTC.</summary>
    public static RentalPeriod FromUtc(DateTime pickupUtc, DateTime returnUtc, TimeZoneInfo timeZone) =>
        new(
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(pickupUtc, DateTimeKind.Utc), timeZone),
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(returnUtc, DateTimeKind.Utc), timeZone),
            returnUtc - pickupUtc);

    /// <summary>Local pickup time.</summary>
    public DateTime PickupAt { get; }

    /// <summary>Local return time.</summary>
    public DateTime ReturnAt { get; }

    public TimeSpan Duration => _elapsed ?? ReturnAt - PickupAt;

    public bool IsShortRental => Duration < TimeSpan.FromHours(24);

    /// <summary>Started hours.</summary>
    public int ChargedHours => (int)Math.Ceiling(Duration.TotalHours);

    /// <summary>Started 24 h periods, at least 1.</summary>
    public int ChargedDays => Math.Max(1, (int)Math.Ceiling(Duration.TotalHours / 24));

    /// <summary>Calendar dates that are charged: one per charged day, starting on the pickup date.</summary>
    public IReadOnlyList<DateOnly> ChargedDates =>
        Enumerable.Range(0, ChargedDays).Select(i => DateOnly.FromDateTime(PickupAt).AddDays(i)).ToList();
}

public sealed record RentalRates(decimal HourlyRate, decimal DailyRate);

/// <summary>What Pricing needs to know about the customer.</summary>
public sealed record CustomerProfile(DateOnly? DateOfBirth = null, LoyaltyTier LoyaltyTier = LoyaltyTier.None, bool IsCorporate = false)
{
    public static readonly CustomerProfile Anonymous = new();

    public bool IsYoungDriver(DateOnly onDate, int maxAge)
    {
        if (DateOfBirth is not { } dob)
        {
            return false;
        }

        var age = onDate.Year - dob.Year;
        if (dob.AddYears(age) > onDate)
        {
            age--;
        }

        return age < maxAge;
    }
}

/// <summary>Everything a strategy may use.</summary>
public sealed record PricingContext(
    RentalPeriod Period,
    RentalRates Rates,
    PricingPolicy Policy,
    IReadOnlyList<Season> Seasons,
    CustomerProfile Customer);
