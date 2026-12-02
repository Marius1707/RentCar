using RentCar.Modules.Reporting.Domain.Calculations;
using RentCar.Modules.Reporting.Domain.ReadModel;

namespace RentCar.Tests.Reporting;

public sealed class OccupancyCalculationTests
{
    private readonly ReportingHarness _h = new();

    private (DateTime From, DateTime To) Week() => (_h.Local(11, 23), _h.Local(11, 30)); // 23–29 Nov, 168 h

    [Fact]
    public void Occupancy_is_booked_hours_over_hours_in_the_fleet()
    {
        var car = _h.AddVehicle();
        var booking = _h.AddBooking(car, _h.Local(11, 23, 10), _h.Local(11, 25, 10), "Completed", 1000m); // 48 h
        var (from, to) = Week();

        var result = OccupancyCalculator.ForVehicle(car, [booking], from, to);

        Assert.Equal(168, result.AvailableHours, 3);
        Assert.Equal(48, result.OccupiedHours, 3);
        Assert.Equal(28.57m, result.Percent);
    }

    [Fact]
    public void Overlapping_intervals_count_once_and_cancelled_bookings_do_not_count()
    {
        var car = _h.AddVehicle();
        var (from, to) = Week();
        IReadOnlyList<BookingFact> bookings =
        [
            _h.AddBooking(car, _h.Local(11, 23, 10), _h.Local(11, 25, 10), "Completed"),
            _h.AddBooking(car, _h.Local(11, 24, 22), _h.Local(11, 26, 10), "Confirmed"),     // overlaps: merged to 23 10:00 – 26 10:00
            _h.AddBooking(car, _h.Local(11, 27, 10), _h.Local(11, 28, 10), "Cancelled"),
            _h.AddBooking(car, _h.Local(11, 27, 10), _h.Local(11, 28, 10), "NoShow")
        ];

        Assert.Equal(72, OccupancyCalculator.ForVehicle(car, bookings, from, to).OccupiedHours, 3);
    }

    [Fact]
    public void A_booking_is_cut_at_the_period_and_a_vehicle_counts_only_from_its_registration()
    {
        var old = _h.AddVehicle();
        var newer = _h.AddVehicle(registeredAt: _h.Local(11, 27)); // in the fleet 3 of the 7 days
        var spilling = _h.AddBooking(old, _h.Local(11, 28, 12), _h.Local(12, 2, 12), "Active"); // 36 h inside the week
        var (from, to) = Week();

        var fleet = OccupancyCalculator.ForFleet([old, newer], [spilling], from, to);

        Assert.Equal(168 + 72, fleet.AvailableHours, 3);
        Assert.Equal(36, fleet.OccupiedHours, 3);
        Assert.Equal(15m, fleet.Percent);
    }

    [Fact]
    public void An_empty_fleet_has_zero_occupancy()
    {
        var (from, to) = Week();
        Assert.Equal(0m, OccupancyCalculator.ForFleet([], [], from, to).Percent);
    }
}

public sealed class RevenueAndRateCalculationTests
{
    private readonly ReportingHarness _h = new();

    [Fact]
    public void Completed_booking_shows_extras_fees_damages_and_a_refunded_extension_grossed_up()
    {
        var car = _h.AddVehicle();
        var booking = _h.AddBooking(car, _h.Local(11, 23), _h.Local(11, 25), "Completed", total: 1300m, paid: 1500m, refunded: 200m,
            lines: [new("Base", "2 zile", 1000m), new("Extra", "GPS", 300m, "Gps")],
            charges: [new("Fuel", "Combustibil", 150m), new("Damage", "Zgârietură", 400m)]);

        var r = RevenueCalculator.ForBooking(booking);

        Assert.Equal(new RevenueBreakdown(Rental: 1200m, Extras: 300m, Fees: 150m, Damages: 400m, Penalties: 0m, Refunds: 200m), r);
        Assert.Equal(1850m, r.Net); // price 1300 + fees 150 + damage 400
        Assert.Equal(2050m, r.Gross);
        Assert.Equal(booking.ClosedAt, RevenueCalculator.RecognisedAt(booking));
    }

    [Fact]
    public void Cancelled_booking_earns_the_penalty_and_shows_the_refund()
    {
        var car = _h.AddVehicle();
        var booking = _h.AddBooking(car, _h.Local(11, 26), _h.Local(11, 27), "Cancelled", total: 800m, paid: 800m, refunded: 600m,
            charges: [new("CancellationPenalty", "Penalizare", 200m)]);

        var r = RevenueCalculator.ForBooking(booking);

        Assert.Equal(200m, r.Penalties);
        Assert.Equal(600m, r.Refunds);
        Assert.Equal(200m, r.Net);
    }

    [Theory]
    [InlineData("Rejected", 0)]
    [InlineData("Expired", 0)]
    [InlineData("Active", 0)]
    [InlineData("Confirmed", 0)]
    public void Rejected_and_open_bookings_earn_nothing(string status, decimal net)
    {
        var car = _h.AddVehicle();
        var booking = _h.AddBooking(car, _h.Local(11, 26), _h.Local(11, 27), status, total: 500m, paid: 500m, refunded: status == "Rejected" ? 500m : 0m);

        Assert.Equal(net, RevenueCalculator.ForBooking(booking).Net);
    }

    [Fact]
    public void Only_a_charged_late_damage_is_revenue_of_its_own()
    {
        var late = DamageFact.FromSnapshot(new DamageCaseSnapshot(Guid.NewGuid(), ReportingHarness.PartnerA, Guid.NewGuid(), Guid.NewGuid(), null, "x", 2, true, "Charged",
            100m, 250m, 250m, 250m, "MDL", _h.Local(11, 27), _h.Local(11, 27, 12), _h.Local(11, 27, 12)));
        var atReturn = DamageFact.FromSnapshot(new DamageCaseSnapshot(Guid.NewGuid(), ReportingHarness.PartnerA, Guid.NewGuid(), Guid.NewGuid(), null, "x", 2, false, "Charged",
            100m, 250m, 250m, 250m, "MDL", _h.Local(11, 27), _h.Local(11, 27, 12), _h.Local(11, 27, 12)));

        Assert.Equal(250m, RevenueCalculator.ForLateDamage(late).Damages);
        Assert.True(RevenueCalculator.ForLateDamage(atReturn).IsZero); // already in the booking's damage fees
    }

    [Fact]
    public void Rates_count_only_bookings_that_were_paid()
    {
        var car = _h.AddVehicle();
        var statuses = new[] { "Completed", "Completed", "Completed", "Completed", "Completed", "Cancelled", "Cancelled", "NoShow", "Rejected", "Expired", "Expired", "Held", "Draft" };
        var bookings = statuses.Select(s => _h.AddBooking(car, _h.Local(11, 26), _h.Local(11, 27), s)).ToList();

        var rates = BookingRates.For(bookings);

        Assert.Equal(9, rates.Bookings);
        Assert.Equal(22.22m, rates.CancellationRate);
        Assert.Equal(11.11m, rates.NoShowRate);
        Assert.Equal(11.11m, rates.RejectionRate);
        Assert.Equal(0m, BookingRates.For([]).CancellationRate);
    }

    [Theory]
    [InlineData(700, 1000, true)]
    [InlineData(600, 1000, true)]
    [InlineData(500, 1000, false)]
    [InlineData(100, 0, true)]
    [InlineData(0, 0, false)]
    public void Sale_candidate_when_maintenance_reaches_the_threshold_of_revenue(decimal cost, decimal revenue, bool candidate) =>
        Assert.Equal(candidate, new CostRevenue(cost, revenue).IsSaleCandidate(60m));
}

public sealed class ReportPeriodTests
{
    private static readonly TimeZoneInfo Chisinau = TimeZoneInfo.FindSystemTimeZoneById("Europe/Chisinau");

    [Fact]
    public void Weeks_start_on_Monday_and_the_edges_may_be_partial()
    {
        var buckets = new ReportPeriod(new DateOnly(2026, 11, 25), new DateOnly(2026, 12, 8), Chisinau).Buckets(Granularity.Week);

        Assert.Equal(["2026-W48", "2026-W49", "2026-W50"], buckets.Select(b => b.Label));
        Assert.Equal((new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 29)), (buckets[0].From, buckets[0].To));
        Assert.Equal((new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 6)), (buckets[1].From, buckets[1].To));
        Assert.Equal((new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 8)), (buckets[2].From, buckets[2].To));
    }

    [Fact]
    public void Months_follow_the_calendar()
    {
        var buckets = new ReportPeriod(new DateOnly(2026, 10, 15), new DateOnly(2026, 12, 10), Chisinau).Buckets(Granularity.Month);

        Assert.Equal(["2026-10", "2026-11", "2026-12"], buckets.Select(b => b.Label));
        Assert.Equal(new DateOnly(2026, 11, 30), buckets[1].To);
    }

    [Fact]
    public void Local_days_are_converted_to_utc_and_the_dst_change_day_has_25_hours()
    {
        var period = new ReportPeriod(new DateOnly(2026, 10, 24), new DateOnly(2026, 10, 26), Chisinau);
        var days = period.Buckets(Granularity.Day);

        Assert.Equal(new DateTime(2026, 10, 23, 21, 0, 0, DateTimeKind.Utc), period.FromUtc); // 00:00 EEST (UTC+3)
        Assert.Equal(new DateTime(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc), period.ToUtc);   // 00:00 EET (UTC+2)
        Assert.Equal([24, 25, 24], days.Select(d => (int)(d.ToUtc - d.FromUtc).TotalHours));
    }
}
