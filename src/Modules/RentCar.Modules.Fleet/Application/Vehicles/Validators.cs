using System.Text.RegularExpressions;
using FluentValidation;

namespace RentCar.Modules.Fleet.Application.Vehicles;

/// <summary>Rules shared by register and update requests.</summary>
internal sealed class VehicleDetailsValidator : AbstractValidator<IVehicleDetails>
{
    public VehicleDetailsValidator(TimeProvider timeProvider)
    {
        var maxYear = timeProvider.GetUtcNow().Year + 1;

        RuleFor(x => x.CurrentLocationId).NotEmpty();
        RuleFor(x => x.RegistrationNumber).NotEmpty().MaximumLength(15);
        RuleFor(x => x.Make).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Model).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Year).InclusiveBetween(1990, maxYear);
        RuleFor(x => x.Mileage).GreaterThanOrEqualTo(0);
        RuleFor(x => x.FuelType).IsInEnum();
        RuleFor(x => x.Transmission).IsInEnum();
        RuleFor(x => x.Seats).InclusiveBetween(1, 60);
        RuleFor(x => x.Class).IsInEnum();
        RuleFor(x => x.Color).NotEmpty().MaximumLength(50);
        RuleForEach(x => x.Photos).NotEmpty().MaximumLength(2048);
        RuleForEach(x => x.Features).NotEmpty().MaximumLength(100);
    }
}

public sealed partial class RegisterVehicleRequestValidator : AbstractValidator<RegisterVehicleRequest>
{
    public RegisterVehicleRequestValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x.PartnerId).NotEmpty();
        RuleFor(x => x.Vin)
            .NotEmpty()
            .Must(vin => VinRegex().IsMatch(vin.Replace(" ", string.Empty).ToUpperInvariant()))
            .WithMessage("VIN must have 17 characters (digits and letters except I, O, Q).");

        Include(new VehicleDetailsValidator(timeProvider));
    }

    // ISO 3779: 17 characters, letters I, O and Q are not used.
    [GeneratedRegex("^[A-HJ-NPR-Z0-9]{17}$")]
    private static partial Regex VinRegex();
}

public sealed class UpdateVehicleRequestValidator : AbstractValidator<UpdateVehicleRequest>
{
    public UpdateVehicleRequestValidator(TimeProvider timeProvider)
    {
        Include(new VehicleDetailsValidator(timeProvider));
    }
}

public sealed class ChangeVehicleStatusRequestValidator : AbstractValidator<ChangeVehicleStatusRequest>
{
    public ChangeVehicleStatusRequestValidator()
    {
        RuleFor(x => x.Transition).IsInEnum();
        RuleFor(x => x.Reason).MaximumLength(500);
    }
}

public sealed class AddVehicleDocumentRequestValidator : AbstractValidator<AddVehicleDocumentRequest>
{
    public AddVehicleDocumentRequestValidator()
    {
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Number).NotEmpty().MaximumLength(50);
        RuleFor(x => x.ExpiresOn).GreaterThan(x => x.ValidFrom).WithMessage("ExpiresOn must be after ValidFrom.");
    }
}

public sealed class VehicleSearchQueryValidator : AbstractValidator<VehicleSearchQuery>
{
    public VehicleSearchQueryValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Text).MaximumLength(100);
        RuleFor(x => x.MinSeats).GreaterThan(0).When(x => x.MinSeats.HasValue);
        RuleFor(x => x.YearTo)
            .GreaterThanOrEqualTo(x => x.YearFrom)
            .When(x => x.YearFrom.HasValue && x.YearTo.HasValue);
    }
}
