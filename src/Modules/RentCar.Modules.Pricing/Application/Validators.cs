using FluentValidation;
using RentCar.Modules.Pricing.Domain.Configuration;

namespace RentCar.Modules.Pricing.Application;

internal static class MoneyRules
{
    /// <summary>Non-negative amount with at most 2 decimals.</summary>
    public static IRuleBuilderOptions<T, decimal> Amount<T>(this IRuleBuilder<T, decimal> rule) =>
        rule.GreaterThanOrEqualTo(0).PrecisionScale(12, 2, ignoreTrailingZeros: true);

    public static IRuleBuilderOptions<T, decimal> Percent<T>(this IRuleBuilder<T, decimal> rule, decimal min, decimal max) =>
        rule.InclusiveBetween(min, max).PrecisionScale(5, 2, ignoreTrailingZeros: true);
}

public sealed class PriceQuoteRequestValidator : AbstractValidator<PriceQuoteRequest>
{
    public const int MaxRentalDays = 90;

    public PriceQuoteRequestValidator()
    {
        RuleFor(x => x.PartnerId).NotEmpty();
        RuleFor(x => x)
            .Must(x => x.VehicleId is not null || x.VehicleClass is not null)
            .WithName("Vehicle")
            .WithMessage("Either VehicleId or VehicleClass is required.");
        RuleFor(x => x.VehicleClass).IsInEnum().When(x => x.VehicleClass is not null);
        RuleFor(x => x.ReturnAt).GreaterThan(x => x.PickupAt).WithMessage("ReturnAt must be after PickupAt.");
        RuleFor(x => x)
            .Must(x => x.ReturnAt - x.PickupAt <= TimeSpan.FromDays(MaxRentalDays))
            .WithName("ReturnAt")
            .WithMessage($"A rental cannot exceed {MaxRentalDays} days.");
        RuleFor(x => x.PromoCode).MaximumLength(40);
        RuleForEach(x => x.Extras).ChildRules(extra =>
        {
            extra.RuleFor(e => e.Type).IsInEnum()
                .NotEqual(ExtraType.YoungDriverFee).WithMessage("The young driver fee is added automatically.");
            extra.RuleFor(e => e.Quantity).InclusiveBetween(1, 5);
        });
        RuleFor(x => x.Extras)
            .Must(extras => extras!.Select(e => e.Type).Distinct().Count() == extras!.Count)
            .When(x => x.Extras is not null)
            .WithMessage("Each extra can appear once; use Quantity for more.");
        RuleFor(x => x.Customer!.LoyaltyTier).IsInEnum().When(x => x.Customer is not null);
    }
}

public sealed class TariffRequestValidator : AbstractValidator<TariffRequest>
{
    public TariffRequestValidator()
    {
        RuleFor(x => x.VehicleClass).IsInEnum();
        RuleFor(x => x.HourlyRate).Amount().GreaterThan(0);
        RuleFor(x => x.DailyRate).Amount().GreaterThan(0);
        RuleFor(x => x.DepositAmount).Amount();
    }
}

public sealed class PricingPolicyRequestValidator : AbstractValidator<PricingPolicyRequest>
{
    public PricingPolicyRequestValidator()
    {
        RuleFor(x => x.Currency).NotEmpty().Length(3);
        RuleFor(x => x.DurationTiers).NotEmpty();
        RuleForEach(x => x.DurationTiers).ChildRules(tier =>
        {
            tier.RuleFor(t => t.MinDays).GreaterThanOrEqualTo(1);
            tier.RuleFor(t => t.Percent).Percent(0, 90);
        });
        RuleFor(x => x.DurationTiers)
            .Must(t => t.Select(x => x.MinDays).Distinct().Count() == t.Count)
            .WithMessage("Each tier must start at a different number of days.");
        RuleFor(x => x.WeekendSurchargePercent).Percent(-50, 200);
        RuleFor(x => x.CorporateDiscountPercent).Percent(0, 90);
        RuleFor(x => x.BronzeDiscountPercent).Percent(0, 90);
        RuleFor(x => x.SilverDiscountPercent).Percent(0, 90);
        RuleFor(x => x.GoldDiscountPercent).Percent(0, 90);
        RuleFor(x => x.YoungDriverMaxAge).InclusiveBetween(18, 30);
    }
}

public sealed class SeasonRequestValidator : AbstractValidator<SeasonRequest>
{
    public SeasonRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate);
        RuleFor(x => x.Percent).Percent(-50, 200).NotEqual(0);
    }
}

public sealed class PromoCodeRequestValidator : AbstractValidator<PromoCodeRequest>
{
    public PromoCodeRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(40).Matches("^[A-Za-z0-9_-]+$");
        RuleFor(x => x.DiscountType).IsInEnum();
        RuleFor(x => x.Value).Amount().GreaterThan(0);
        RuleFor(x => x.Value).LessThanOrEqualTo(100).When(x => x.DiscountType == PromoDiscountType.Percent);
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom);
        RuleFor(x => x.MaxUses).GreaterThan(0).When(x => x.MaxUses is not null);
    }
}

public sealed class ExtraOptionRequestValidator : AbstractValidator<ExtraOptionRequest>
{
    public ExtraOptionRequestValidator()
    {
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PriceType).IsInEnum();
        RuleFor(x => x.Price).Amount();
    }
}
