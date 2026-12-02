using RentCar.Shared.Domain;

namespace RentCar.Modules.Bookings.Domain;

/// <summary>Penalty applied when cancelling at least <see cref="MinHoursBeforePickup"/> hours before pickup.</summary>
public sealed class CancellationTier
{
    private CancellationTier()
    {
        // EF Core
    }

    public CancellationTier(int minHoursBeforePickup, decimal penaltyPercent)
    {
        MinHoursBeforePickup = minHoursBeforePickup;
        PenaltyPercent = penaltyPercent;
    }

    public int MinHoursBeforePickup { get; private set; }

    public decimal PenaltyPercent { get; private set; }
}

/// <summary>
/// Booking rules of one company (spec §3, §5): hold time, buffer, no-show, cancellation tiers,
/// driver eligibility and after-return fees. A company without a stored policy uses <see cref="CreateDefault"/>.
/// </summary>
public sealed class BookingPolicy : AggregateRoot
{
    private List<CancellationTier> _cancellationTiers = [];

    private BookingPolicy()
    {
        // EF Core
    }

    private BookingPolicy(Guid partnerId) => PartnerId = partnerId;

    public Guid PartnerId { get; private set; }

    public int HoldMinutes { get; private set; }

    public int BufferMinutes { get; private set; }

    public int NoShowToleranceMinutes { get; private set; }

    public decimal NoShowPenaltyPercent { get; private set; }

    /// <summary>Ordered by MinHoursBeforePickup descending.</summary>
    public IReadOnlyList<CancellationTier> CancellationTiers => _cancellationTiers;

    public int MinDriverAge { get; private set; }

    public int MinLicenseYears { get; private set; }

    public int PremiumMinDriverAge { get; private set; }

    public int PremiumMinLicenseYears { get; private set; }

    public int IncludedKmPerDay { get; private set; }

    public decimal ExtraKmFee { get; private set; }

    /// <summary>Charged per percent of tank missing at return.</summary>
    public decimal FuelFeePerPercent { get; private set; }

    public int LateReturnGraceMinutes { get; private set; }

    public decimal LateFeePerHour { get; private set; }

    public decimal CleaningFee { get; private set; }

    /// <summary>
    /// Spec defaults: hold 15 min, buffer 2 h, no-show after 30 min (100% penalty), cancellation free &gt;48 h,
    /// 50% between 48 and 24 h, 100% under 24 h; driver 21 y / licence 2 y, Premium 25 y / 3 y.
    /// </summary>
    public static BookingPolicy CreateDefault(Guid partnerId)
    {
        var policy = new BookingPolicy(partnerId);
        policy.Update(
            holdMinutes: 15,
            bufferMinutes: 120,
            noShowToleranceMinutes: 30,
            noShowPenaltyPercent: 100m,
            cancellationTiers: [new(48, 0m), new(24, 50m), new(0, 100m)],
            minDriverAge: 21,
            minLicenseYears: 2,
            premiumMinDriverAge: 25,
            premiumMinLicenseYears: 3,
            includedKmPerDay: 300,
            extraKmFee: 2m,
            fuelFeePerPercent: 15m,
            lateReturnGraceMinutes: 59,
            lateFeePerHour: 100m,
            cleaningFee: 250m);
        return policy;
    }

    public void Update(
        int holdMinutes,
        int bufferMinutes,
        int noShowToleranceMinutes,
        decimal noShowPenaltyPercent,
        IEnumerable<CancellationTier> cancellationTiers,
        int minDriverAge,
        int minLicenseYears,
        int premiumMinDriverAge,
        int premiumMinLicenseYears,
        int includedKmPerDay,
        decimal extraKmFee,
        decimal fuelFeePerPercent,
        int lateReturnGraceMinutes,
        decimal lateFeePerHour,
        decimal cleaningFee)
    {
        HoldMinutes = holdMinutes;
        BufferMinutes = bufferMinutes;
        NoShowToleranceMinutes = noShowToleranceMinutes;
        NoShowPenaltyPercent = noShowPenaltyPercent;
        _cancellationTiers = cancellationTiers.OrderByDescending(t => t.MinHoursBeforePickup).ToList();
        MinDriverAge = minDriverAge;
        MinLicenseYears = minLicenseYears;
        PremiumMinDriverAge = premiumMinDriverAge;
        PremiumMinLicenseYears = premiumMinLicenseYears;
        IncludedKmPerDay = includedKmPerDay;
        ExtraKmFee = extraKmFee;
        FuelFeePerPercent = fuelFeePerPercent;
        LateReturnGraceMinutes = lateReturnGraceMinutes;
        LateFeePerHour = lateFeePerHour;
        CleaningFee = cleaningFee;
    }

    /// <summary>
    /// Penalty % for cancelling <paramref name="timeBeforePickup"/> before pickup: the tier with the largest
    /// threshold that is still ≤ the time left. After the pickup time the strictest tier applies.
    /// </summary>
    public decimal CancellationPenaltyPercent(TimeSpan timeBeforePickup)
    {
        var hours = timeBeforePickup.TotalHours;
        var tier = _cancellationTiers.FirstOrDefault(t => hours >= t.MinHoursBeforePickup)
                   ?? _cancellationTiers.LastOrDefault();
        return tier?.PenaltyPercent ?? 0m;
    }

    public int MinAgeFor(VehicleClass vehicleClass) =>
        vehicleClass == VehicleClass.Premium ? PremiumMinDriverAge : MinDriverAge;

    public int MinLicenseYearsFor(VehicleClass vehicleClass) =>
        vehicleClass == VehicleClass.Premium ? PremiumMinLicenseYears : MinLicenseYears;
}
