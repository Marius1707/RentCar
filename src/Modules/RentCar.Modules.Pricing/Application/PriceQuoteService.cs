using FluentValidation;
using RentCar.Modules.Pricing.Domain;
using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Results;
using RentCar.Shared.Time;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Pricing.Application;

public interface IPriceQuoteService
{
    Task<Result<PriceQuoteDto>> QuoteAsync(PriceQuoteRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Loads tariffs, policy, seasons, extras and promo code, then delegates to <see cref="QuoteCalculator"/>.</summary>
internal sealed class PriceQuoteService(
    IPricingRepository repository,
    IPartnerDirectory partnerDirectory,
    IFleetDirectory fleetDirectory,
    QuoteCalculator calculator,
    IClock clock,
    IValidator<PriceQuoteRequest> validator) : IPriceQuoteService
{
    public async Task<Result<PriceQuoteDto>> QuoteAsync(PriceQuoteRequest request, CancellationToken cancellationToken = default)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
        {
            return validationError;
        }

        if (!await partnerDirectory.PartnerExistsAsync(request.PartnerId, cancellationToken))
        {
            return PricingErrors.PartnerNotFound(request.PartnerId);
        }

        // Vehicle class: from the vehicle (Fleet, through the Shared contract) or from the request.
        VehicleClass vehicleClass;
        if (request.VehicleId is { } vehicleId)
        {
            var vehicle = await fleetDirectory.GetVehicleAsync(vehicleId, cancellationToken);
            if (vehicle is null || vehicle.PartnerId != request.PartnerId)
            {
                return PricingErrors.VehicleNotFound(vehicleId);
            }

            vehicleClass = vehicle.Class;
        }
        else
        {
            vehicleClass = request.VehicleClass!.Value;
        }

        var tariff = await repository.FindTariffForQuoteAsync(request.PartnerId, request.VehicleId, vehicleClass, cancellationToken);
        if (tariff is null)
        {
            return PricingErrors.NoTariff(vehicleClass);
        }

        // UTC instants (from Booking or with "Z") are converted to Chisinau time: weekends and seasons follow the
        // local calendar. Times without a zone are taken as local already.
        var period = request.PickupAt.Kind == DateTimeKind.Utc && request.ReturnAt.Kind == DateTimeKind.Utc
            ? RentalPeriod.FromUtc(request.PickupAt, request.ReturnAt, clock.TimeZone)
            : new RentalPeriod(request.PickupAt, request.ReturnAt);
        var policy = await repository.GetPolicyAsync(request.PartnerId, cancellationToken)
                     ?? PricingPolicy.CreateDefault(request.PartnerId);
        var seasons = await repository.ListSeasonsOverlappingAsync(
            request.PartnerId,
            period.ChargedDates[0],
            period.ChargedDates[^1],
            cancellationToken);
        var extras = await repository.ListExtrasAsync(request.PartnerId, cancellationToken);
        var promo = string.IsNullOrWhiteSpace(request.PromoCode)
            ? null
            : await repository.FindPromoCodeAsync(request.PartnerId, PromoCode.Normalize(request.PromoCode), cancellationToken);

        var customer = request.Customer is { } c
            ? new CustomerProfile(c.DateOfBirth, c.LoyaltyTier, c.IsCorporate)
            : CustomerProfile.Anonymous;

        var input = new QuoteInput(
            period,
            new RentalRates(tariff.HourlyRate, tariff.DailyRate),
            tariff.DepositAmount,
            policy,
            seasons,
            extras,
            (request.Extras ?? []).Select(e => new RequestedExtra(e.Type, e.Quantity)).ToList(),
            customer,
            request.PromoCode,
            promo,
            clock.Today);

        var quote = calculator.Calculate(input);
        if (quote.IsFailure)
        {
            return quote.Error;
        }

        var q = quote.Value;
        return new PriceQuoteDto(
            request.PartnerId,
            request.VehicleId,
            vehicleClass,
            request.PickupAt,
            request.ReturnAt,
            q.Strategy,
            q.Currency,
            q.ChargedDays,
            q.ChargedHours,
            q.Lines.Select(l => new PriceLineDto(l.Kind, l.Description, l.Amount, l.Extra)).ToList(),
            q.RentalPrice,
            q.ExtrasTotal,
            q.Subtotal,
            q.PromoDiscount,
            q.Total,
            q.Deposit,
            q.YoungDriverFeeApplied);
    }
}
