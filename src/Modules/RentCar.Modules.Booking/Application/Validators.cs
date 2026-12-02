using FluentValidation;

namespace RentCar.Modules.Bookings.Application;

internal static class BookingRules
{
    public const int MaxRentalDays = 90;

    public static IRuleBuilderOptions<T, DateTime> Utc<T>(this IRuleBuilder<T, DateTime> rule) =>
        rule.Must(d => d.Kind == DateTimeKind.Utc).WithMessage("Use UTC times (ISO 8601 with 'Z').");
}

/// <summary>Rules for a rental interval: UTC, pickup in the future, return after pickup, at most 90 days.</summary>
internal sealed class RentalIntervalValidator : AbstractValidator<IRentalInterval>
{
    public RentalIntervalValidator(TimeProvider time)
    {
        RuleFor(x => x.PickupAt).Utc()
            .GreaterThan(_ => time.GetUtcNow().UtcDateTime).WithMessage("The pickup must be in the future.");
        RuleFor(x => x.ReturnAt).Utc()
            .GreaterThan(x => x.PickupAt).WithMessage("ReturnAt must be after PickupAt.")
            .Must((x, r) => r - x.PickupAt <= TimeSpan.FromDays(BookingRules.MaxRentalDays))
            .WithMessage($"A rental cannot exceed {BookingRules.MaxRentalDays} days.");
    }
}

public sealed class AvailabilityQueryValidator : AbstractValidator<AvailabilityQuery>
{
    public AvailabilityQueryValidator(TimeProvider time)
    {
        RuleFor(x => x.LocationId).NotEmpty();
        Include(new RentalIntervalValidator(time));
        RuleFor(x => x.MinSeats).GreaterThan(0).When(x => x.MinSeats.HasValue);
        RuleFor(x => x.MaxTotalPrice).GreaterThan(0).When(x => x.MaxTotalPrice.HasValue);
    }
}

public sealed class CreateBookingRequestValidator : AbstractValidator<CreateBookingRequest>
{
    public CreateBookingRequestValidator(TimeProvider time)
    {
        RuleFor(x => x.VehicleId).NotEmpty();
        Include(new RentalIntervalValidator(time));
        RuleFor(x => x.PromoCode).MaximumLength(40);
        RuleForEach(x => x.Extras).ChildRules(extra =>
        {
            extra.RuleFor(e => e.Type).IsInEnum()
                .NotEqual(ExtraType.YoungDriverFee).WithMessage("The young driver fee is added automatically.")
                .NotEqual(ExtraType.OneWayDropOff).WithMessage("Choose a different ReturnLocationId instead; the one-way fee is added automatically.");
            extra.RuleFor(e => e.Quantity).InclusiveBetween(1, 5);
        });
        RuleFor(x => x.Extras)
            .Must(e => e!.Select(x => x.Type).Distinct().Count() == e!.Count)
            .When(x => x.Extras is not null)
            .WithMessage("Each extra can appear once; use Quantity for more.");
    }
}

public sealed class RebookRequestValidator : AbstractValidator<RebookRequest>
{
    public RebookRequestValidator(TimeProvider time) => Include(new RentalIntervalValidator(time));
}

public sealed class ReasonRequestValidator : AbstractValidator<ReasonRequest>
{
    public ReasonRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

public sealed class ExtendBookingRequestValidator : AbstractValidator<ExtendBookingRequest>
{
    public ExtendBookingRequestValidator() => RuleFor(x => x.NewReturnAt).Utc();
}

public sealed class StartRentalRequestValidator : AbstractValidator<StartRentalRequest>
{
    public StartRentalRequestValidator()
    {
        RuleFor(x => x.Mileage).GreaterThanOrEqualTo(0);
        RuleFor(x => x.FuelLevelPercent).InclusiveBetween(0, 100);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public sealed class FinishRentalRequestValidator : AbstractValidator<FinishRentalRequest>
{
    public FinishRentalRequestValidator()
    {
        RuleFor(x => x.Mileage).GreaterThanOrEqualTo(0);
        RuleFor(x => x.FuelLevelPercent).InclusiveBetween(0, 100);
        RuleFor(x => x.TrafficFines).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, true);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public sealed class BookingPolicyRequestValidator : AbstractValidator<BookingPolicyRequest>
{
    public BookingPolicyRequestValidator()
    {
        RuleFor(x => x.HoldMinutes).InclusiveBetween(5, 60);
        RuleFor(x => x.BufferMinutes).InclusiveBetween(0, 24 * 60);
        RuleFor(x => x.NoShowToleranceMinutes).InclusiveBetween(0, 24 * 60);
        RuleFor(x => x.NoShowPenaltyPercent).InclusiveBetween(0, 100);
        RuleFor(x => x.CancellationTiers).NotEmpty()
            .Must(t => t.Any(x => x.MinHoursBeforePickup == 0)).WithMessage("A tier starting at 0 hours is required.")
            .Must(t => t.Select(x => x.MinHoursBeforePickup).Distinct().Count() == t.Count).WithMessage("Tier thresholds must be different.");
        RuleForEach(x => x.CancellationTiers).ChildRules(t =>
        {
            t.RuleFor(x => x.MinHoursBeforePickup).GreaterThanOrEqualTo(0);
            t.RuleFor(x => x.PenaltyPercent).InclusiveBetween(0, 100);
        });
        RuleFor(x => x.MinDriverAge).InclusiveBetween(18, 30);
        RuleFor(x => x.PremiumMinDriverAge).InclusiveBetween(18, 35);
        RuleFor(x => x.MinLicenseYears).InclusiveBetween(0, 10);
        RuleFor(x => x.PremiumMinLicenseYears).InclusiveBetween(0, 15);
        RuleFor(x => x.IncludedKmPerDay).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ExtraKmFee).GreaterThanOrEqualTo(0);
        RuleFor(x => x.FuelFeePerPercent).GreaterThanOrEqualTo(0);
        RuleFor(x => x.LateReturnGraceMinutes).InclusiveBetween(0, 24 * 60);
        RuleFor(x => x.LateFeePerHour).GreaterThanOrEqualTo(0);
        RuleFor(x => x.CleaningFee).GreaterThanOrEqualTo(0);
    }
}
