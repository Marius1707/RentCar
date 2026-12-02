using FluentValidation;

namespace RentCar.Modules.Inspections.Application;

internal sealed class CreateInspectionRequestValidator : AbstractValidator<CreateInspectionRequest>
{
    public CreateInspectionRequestValidator()
    {
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.Reason).MaximumLength(300);
    }
}

internal sealed class ReadingsRequestValidator : AbstractValidator<ReadingsRequest>
{
    public ReadingsRequestValidator()
    {
        RuleFor(x => x.Mileage).GreaterThanOrEqualTo(0);
        RuleFor(x => x.FuelLevelPercent).InclusiveBetween(0, 100);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

internal sealed class ChecklistRequestValidator : AbstractValidator<ChecklistRequest>
{
    public ChecklistRequestValidator()
    {
        RuleFor(x => x.Items).NotEmpty();
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.Code).NotEmpty().MaximumLength(50);
            item.RuleFor(i => i.Result).IsInEnum();
            item.RuleFor(i => i.Note).MaximumLength(500);
        });
    }
}

internal sealed class AddDamageRequestValidator : AbstractValidator<AddDamageRequest>
{
    public AddDamageRequestValidator()
    {
        RuleFor(x => x.Zone).IsInEnum();
        RuleFor(x => x.Component).IsInEnum();
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Severity).InclusiveBetween(1, 5);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(500);
        RuleForEach(x => x.Photos).NotEmpty().MaximumLength(4_000_000);
    }
}

internal sealed class PhotoRequestValidator : AbstractValidator<PhotoRequest>
{
    public PhotoRequestValidator() => RuleFor(x => x.ImageBase64).NotEmpty().MaximumLength(4_000_000);
}

internal sealed class ConfirmationOtpRequestValidator : AbstractValidator<ConfirmationOtpRequest>
{
    public ConfirmationOtpRequestValidator() => RuleFor(x => x.Channel).IsInEnum();
}

internal sealed class ConfirmWithOtpRequestValidator : AbstractValidator<ConfirmWithOtpRequest>
{
    public ConfirmWithOtpRequestValidator()
    {
        RuleFor(x => x.ChallengeId).NotEmpty();
        RuleFor(x => x.Code).NotEmpty().Matches(@"^\s*\d{6}\s*$").WithMessage("The code has 6 digits.");
    }
}

internal sealed class ConfirmHandwrittenRequestValidator : AbstractValidator<ConfirmHandwrittenRequest>
{
    public ConfirmHandwrittenRequestValidator() => RuleFor(x => x.ImageBase64).NotEmpty().MaximumLength(2_000_000);
}

internal sealed class EstimateRequestValidator : AbstractValidator<EstimateRequest>
{
    public EstimateRequestValidator()
    {
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, true);
        RuleFor(x => x.Note).MaximumLength(1000);
        RuleFor(x => x.PartsCost).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, true).When(x => x.PartsCost.HasValue);
        RuleFor(x => x.LaborCost).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, true).When(x => x.LaborCost.HasValue);
        RuleFor(x => x.Amount)
            .Equal(x => (x.PartsCost ?? 0) + (x.LaborCost ?? 0))
            .When(x => x.PartsCost.HasValue || x.LaborCost.HasValue)
            .WithMessage("The amount must be the parts cost plus the labour cost.");
    }
}

internal sealed class ApproveRequestValidator : AbstractValidator<ApproveRequest>
{
    public ApproveRequestValidator() => RuleFor(x => x.Amount).GreaterThanOrEqualTo(0).When(x => x.Amount.HasValue);
}

internal sealed class WaiveRequestValidator : AbstractValidator<WaiveRequest>
{
    public WaiveRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}
