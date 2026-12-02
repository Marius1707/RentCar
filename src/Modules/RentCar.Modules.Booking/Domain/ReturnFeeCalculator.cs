namespace RentCar.Modules.Bookings.Domain;

/// <summary>
/// Fees after return (spec §4): missing fuel, extra km, late return, cleaning, damages, traffic fines.
/// Pure function of the booking, the company policy and the return inspection.
/// </summary>
public static class ReturnFeeCalculator
{
    public static IReadOnlyList<BookingCharge> Calculate(
        Booking booking,
        BookingPolicy policy,
        InspectionReport returnInspection,
        decimal trafficFines,
        DateTime returnedAt)
    {
        var fees = new List<BookingCharge>();
        var condition = returnInspection.Condition;

        // Extra km (unless the Unlimited km extra was bought)
        if (!booking.HasExtra(ExtraType.UnlimitedKm) && booking.PickupMileage is { } startKm)
        {
            var driven = condition.Mileage - startKm;
            var included = policy.IncludedKmPerDay * booking.ChargedDays;
            var extraKm = driven - included;
            if (extraKm > 0)
            {
                fees.Add(new BookingCharge(BookingChargeKind.ExtraKm,
                    $"Depășire kilometri: {extraKm} km × {policy.ExtraKmFee:0.00} (inclus {included} km)", extraKm * policy.ExtraKmFee));
            }
        }

        // Fuel
        var missingFuel = (booking.PickupFuelLevel ?? 100) - condition.FuelLevelPercent;
        if (missingFuel > 0)
        {
            fees.Add(new BookingCharge(BookingChargeKind.Fuel,
                $"Combustibil lipsă: {missingFuel}% × {policy.FuelFeePerPercent:0.00}", missingFuel * policy.FuelFeePerPercent));
        }

        // Late return (grace period, then every started hour)
        var late = returnedAt - booking.ReturnAt;
        if (late > TimeSpan.FromMinutes(policy.LateReturnGraceMinutes))
        {
            var hours = (int)Math.Ceiling(late.TotalHours);
            fees.Add(new BookingCharge(BookingChargeKind.LateReturn,
                $"Întârziere: {hours} h × {policy.LateFeePerHour:0.00}", hours * policy.LateFeePerHour));
        }

        if (!condition.IsClean && policy.CleaningFee > 0)
        {
            fees.Add(new BookingCharge(BookingChargeKind.Cleaning, "Curățare", policy.CleaningFee));
        }

        // Approved damage cases; 0 when covered by the full insurance or waived (nothing to charge).
        fees.AddRange(returnInspection.NewDamages.Where(d => d.EstimatedCost > 0).Select(d =>
            new BookingCharge(BookingChargeKind.Damage, $"Daună: {d.Description}", d.EstimatedCost)));

        if (trafficFines > 0)
        {
            fees.Add(new BookingCharge(BookingChargeKind.TrafficFine, "Amenzi de circulație", trafficFines));
        }

        return fees;
    }
}
