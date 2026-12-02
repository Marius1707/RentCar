using FluentValidation;

namespace RentCar.Modules.Partners.Application;

public sealed class CreatePartnerRequestValidator : AbstractValidator<CreatePartnerRequest>
{
    public CreatePartnerRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Idno).NotEmpty().Matches("^[0-9]{13}$").WithMessage("IDNO must have exactly 13 digits.");
        RuleFor(x => x.ContactEmail).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.ContactPhone).NotEmpty().Matches(@"^\+?[0-9 ()-]{6,20}$");
        RuleFor(x => x.ContactPerson).MaximumLength(200);
        RuleFor(x => x.Website).MaximumLength(300);
    }
}

public sealed class UpdatePartnerRequestValidator : AbstractValidator<UpdatePartnerRequest>
{
    public UpdatePartnerRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ContactEmail).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.ContactPhone).NotEmpty().Matches(@"^\+?[0-9 ()-]{6,20}$");
        RuleFor(x => x.ContactPerson).MaximumLength(200);
        RuleFor(x => x.Website).MaximumLength(300);
    }
}

public sealed class SuspendPartnerRequestValidator : AbstractValidator<SuspendPartnerRequest>
{
    public SuspendPartnerRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

public sealed class LocationRequestValidator : AbstractValidator<LocationRequest>
{
    public LocationRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Address).NotEmpty().MaximumLength(300);
        RuleFor(x => x.City).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Country).NotEmpty().Length(2).WithMessage("Country must be an ISO 3166-1 alpha-2 code.");
        RuleFor(x => x.Phone).MaximumLength(30);
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).When(x => x.Longitude.HasValue);
        RuleFor(x => x)
            .Must(x => x.Latitude.HasValue == x.Longitude.HasValue)
            .WithName("Coordinates")
            .WithMessage("Latitude and longitude must be provided together.");
        RuleForEach(x => x.OpeningHours).ChildRules(day =>
        {
            day.RuleFor(d => d.Day).IsInEnum();
            day.RuleFor(d => d.Closes).GreaterThan(d => d.Opens).WithMessage("Closing time must be after opening time.");
        });
    }
}

public sealed class PartnerListQueryValidator : AbstractValidator<PartnerListQuery>
{
    public PartnerListQueryValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Text).MaximumLength(100);
    }
}
