using RentCar.Modules.Reporting.Domain.ReadModel;

namespace RentCar.Modules.Reporting.Domain.Calculations;

public static class ReportMoney
{
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>Share in percent, 2 decimals; 0 when the whole is 0.</summary>
    public static decimal Percent(decimal part, decimal whole) => whole == 0 ? 0m : Math.Round(part * 100m / whole, 2, MidpointRounding.AwayFromZero);
}

public enum Granularity
{
    Day,
    Week,
    Month
}

/// <summary>A local calendar period [From, To] (both days included) and its UTC bounds.</summary>
public sealed record ReportPeriod(DateOnly From, DateOnly To, TimeZoneInfo TimeZone)
{
    public DateTime FromUtc => UtcStartOf(From);

    /// <summary>Exclusive: midnight after <see cref="To"/>.</summary>
    public DateTime ToUtc => UtcStartOf(To.AddDays(1));

    public int Days => To.DayNumber - From.DayNumber + 1;

    public bool Contains(DateTime utc) => utc >= FromUtc && utc < ToUtc;

    public DateTime UtcStartOf(DateOnly localDay) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDay.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), TimeZone);

    public DateOnly LocalDate(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone));

    /// <summary>Consecutive buckets covering the period (weeks start on Monday; the first / last may be partial).</summary>
    public IReadOnlyList<ReportBucket> Buckets(Granularity granularity)
    {
        var buckets = new List<ReportBucket>();
        var start = From;
        while (start <= To)
        {
            var next = granularity switch
            {
                Granularity.Day => start.AddDays(1),
                Granularity.Week => start.AddDays(7 - ((int)start.DayOfWeek + 6) % 7),
                _ => new DateOnly(start.Year, start.Month, 1).AddMonths(1)
            };
            var end = next.AddDays(-1) < To ? next.AddDays(-1) : To;
            buckets.Add(new ReportBucket(start, end, UtcStartOf(start), UtcStartOf(end.AddDays(1)), Label(granularity, start)));
            start = end.AddDays(1);
        }

        return buckets;
    }

    /// <summary>The bucket a UTC instant falls in (null when outside the period).</summary>
    public static ReportBucket? Find(IReadOnlyList<ReportBucket> buckets, DateTime utc) => buckets.FirstOrDefault(b => utc >= b.FromUtc && utc < b.ToUtc);

    private static string Label(Granularity granularity, DateOnly start) => granularity switch
    {
        Granularity.Day => start.ToString("yyyy-MM-dd"),
        Granularity.Week => $"{System.Globalization.ISOWeek.GetYear(start.ToDateTime(TimeOnly.MinValue))}-W{System.Globalization.ISOWeek.GetWeekOfYear(start.ToDateTime(TimeOnly.MinValue)):00}",
        _ => start.ToString("yyyy-MM")
    };
}

public sealed record ReportBucket(DateOnly From, DateOnly To, DateTime FromUtc, DateTime ToUtc, string Label);

/// <summary>
/// Revenue by category. <see cref="Net"/> = rentals + extras + fees + damages + penalties − refunds.
/// </summary>
public sealed record RevenueBreakdown(decimal Rental, decimal Extras, decimal Fees, decimal Damages, decimal Penalties, decimal Refunds)
{
    public static readonly RevenueBreakdown Zero = new(0, 0, 0, 0, 0, 0);

    public decimal Gross => Rental + Extras + Fees + Damages + Penalties;

    public decimal Net => Gross - Refunds;

    public bool IsZero => this == Zero;

    public static RevenueBreakdown operator +(RevenueBreakdown a, RevenueBreakdown b) =>
        new(a.Rental + b.Rental, a.Extras + b.Extras, a.Fees + b.Fees, a.Damages + b.Damages, a.Penalties + b.Penalties, a.Refunds + b.Refunds);

    public static RevenueBreakdown Sum(IEnumerable<RevenueBreakdown> items) => items.Aggregate(Zero, (total, item) => total + item);
}

/// <summary>
/// When and how much a booking earns (accrual: recognised when the booking is closed, on <see cref="BookingFact.ClosedAt"/>).
/// <list type="bullet">
///   <item>Completed: extras = the Extra price lines; rentals = the rest of the price, grossed up by what was refunded
///         (e.g. a cancelled extension: billed, then refunded); fees and damage fees after the return.</item>
///   <item>Cancelled / no-show: the penalty kept; what was refunded appears as rental billed and refunded (net 0).</item>
///   <item>Rejected: everything refunded (net 0). Expired and open bookings: nothing yet.</item>
/// </list>
/// A late damage (found after the booking was closed) is recognised when the client is charged for it.
/// </summary>
public static class RevenueCalculator
{
    public static RevenueBreakdown ForBooking(BookingFact b) => b.Status switch
    {
        BookingStatusNames.Completed => new RevenueBreakdown(
            Rental: b.TotalPrice - b.ExtrasAmount + b.RefundedAmount,
            Extras: b.ExtrasAmount,
            Fees: b.FeesAmount,
            Damages: b.DamageFeesAmount,
            Penalties: 0m,
            Refunds: b.RefundedAmount),
        BookingStatusNames.Cancelled or BookingStatusNames.NoShow => new RevenueBreakdown(b.RefundedAmount, 0m, 0m, 0m, b.PenaltyAmount, b.RefundedAmount),
        BookingStatusNames.Rejected => new RevenueBreakdown(b.RefundedAmount, 0m, 0m, 0m, 0m, b.RefundedAmount),
        _ => RevenueBreakdown.Zero
    };

    /// <summary>Recognition time of the booking's revenue (null: nothing recognised).</summary>
    public static DateTime? RecognisedAt(BookingFact b) => b.Status is BookingStatusNames.Completed or BookingStatusNames.Cancelled or BookingStatusNames.NoShow or BookingStatusNames.Rejected
        ? b.ClosedAt
        : null;

    /// <summary>A late damage charged separately (the regular damage fees are in the booking's fees).</summary>
    public static RevenueBreakdown ForLateDamage(DamageFact d) =>
        d.IsLate && d.Status == DamageStatusNames.Charged ? new RevenueBreakdown(0m, 0m, 0m, d.ClientCharge, 0m, 0m) : RevenueBreakdown.Zero;

    public static DateTime? RecognisedAt(DamageFact d) => d.IsLate && d.Status == DamageStatusNames.Charged ? d.ApprovedAt ?? d.ClosedAt : null;
}

public sealed record Interval(DateTime From, DateTime To)
{
    public double Hours => Math.Max(0, (To - From).TotalHours);

    public Interval? Intersect(DateTime from, DateTime to)
    {
        var start = From > from ? From : from;
        var end = To < to ? To : to;
        return end > start ? new Interval(start, end) : null;
    }
}

public sealed record OccupancyResult(double AvailableHours, double OccupiedHours)
{
    public decimal Percent => AvailableHours <= 0 ? 0m : Math.Round((decimal)(OccupiedHours / AvailableHours * 100), 2, MidpointRounding.AwayFromZero);

    public static OccupancyResult operator +(OccupancyResult a, OccupancyResult b) => new(a.AvailableHours + b.AvailableHours, a.OccupiedHours + b.OccupiedHours);

    public static readonly OccupancyResult Zero = new(0, 0);
}

/// <summary>
/// Fleet occupancy = hours the vehicles were committed to clients / hours the vehicles were in the fleet.
/// Committed: the booked interval [pickup, return] of Confirmed, Active and Completed bookings (extensions included;
/// an early return does not free the time the client paid for). A vehicle counts from its registration until it is decommissioned.
/// </summary>
public static class OccupancyCalculator
{
    public static OccupancyResult ForVehicle(VehicleFact vehicle, IEnumerable<BookingFact> bookings, DateTime fromUtc, DateTime toUtc)
    {
        var inFleet = new Interval(vehicle.RegisteredAt, vehicle.DecommissionedAt ?? DateTime.MaxValue).Intersect(fromUtc, toUtc);
        if (inFleet is null) return OccupancyResult.Zero;

        var occupied = Merge(bookings
                .Where(b => b.VehicleId == vehicle.Id && BookingStatusNames.Occupying.Contains(b.Status))
                .Select(b => new Interval(b.PickupAt, b.ReturnAt).Intersect(inFleet.From, inFleet.To))
                .OfType<Interval>())
            .Sum(i => i.Hours);
        return new OccupancyResult(inFleet.Hours, occupied);
    }

    public static OccupancyResult ForFleet(IEnumerable<VehicleFact> vehicles, IReadOnlyCollection<BookingFact> bookings, DateTime fromUtc, DateTime toUtc)
    {
        var byVehicle = bookings.ToLookup(b => b.VehicleId);
        return vehicles.Aggregate(OccupancyResult.Zero, (total, v) => total + ForVehicle(v, byVehicle[v.Id], fromUtc, toUtc));
    }

    /// <summary>Overlapping intervals counted once.</summary>
    public static IReadOnlyList<Interval> Merge(IEnumerable<Interval> intervals)
    {
        var merged = new List<Interval>();
        foreach (var interval in intervals.OrderBy(i => i.From))
        {
            if (merged.Count > 0 && interval.From <= merged[^1].To)
            {
                var last = merged[^1];
                merged[^1] = last with { To = interval.To > last.To ? interval.To : last.To };
            }
            else
            {
                merged.Add(interval);
            }
        }

        return merged;
    }
}

/// <summary>Cancellation / no-show / rejection rates over the real bookings (paid at least once: not Draft, Held or Expired).</summary>
public sealed record BookingRates(int Bookings, int Completed, int Cancelled, int NoShows, int Rejected)
{
    public decimal CancellationRate => ReportMoney.Percent(Cancelled, Bookings);

    public decimal NoShowRate => ReportMoney.Percent(NoShows, Bookings);

    public decimal RejectionRate => ReportMoney.Percent(Rejected, Bookings);

    public static BookingRates For(IEnumerable<BookingFact> bookings)
    {
        var real = bookings.Where(b => !BookingStatusNames.Unpaid.Contains(b.Status)).ToList();
        return new BookingRates(
            real.Count,
            real.Count(b => b.Status == BookingStatusNames.Completed),
            real.Count(b => b.Status == BookingStatusNames.Cancelled),
            real.Count(b => b.Status == BookingStatusNames.NoShow),
            real.Count(b => b.Status == BookingStatusNames.Rejected));
    }
}

/// <summary>Maintenance cost / revenue of a vehicle; above the threshold (or costs with no revenue) the vehicle is a candidate for sale.</summary>
public sealed record CostRevenue(decimal Cost, decimal Revenue)
{
    public decimal? RatioPercent => Revenue <= 0 ? null : ReportMoney.Percent(Cost, Revenue);

    public bool IsSaleCandidate(decimal thresholdPercent) => Cost > 0 && (Revenue <= 0 || RatioPercent >= thresholdPercent);
}
