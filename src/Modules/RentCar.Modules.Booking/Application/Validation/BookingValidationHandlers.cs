using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Bookings.Application.Validation;

/// <summary>1. The vehicle is operational and free on [pickup, return + buffer).</summary>
public sealed class VehicleAvailabilityHandler(AvailabilityService availability) : BookingValidationHandler
{
    protected override async Task<Result> CheckAsync(BookingValidationContext context, CancellationToken cancellationToken)
    {
        if (!context.Vehicle.IsOperational)
        {
            return BookingErrors.VehicleNotOperational;
        }

        var free = await availability.IsVehicleFreeAsync(
            context.Vehicle.VehicleId, context.PickupAt, context.ReturnAt, context.Policy.BufferMinutes, context.ExcludeBookingId, cancellationToken);

        return free ? Result.Success() : BookingErrors.VehicleNotAvailable();
    }
}

/// <summary>2. RCA and ITP are valid on every (local, platform time zone) day of the rental.</summary>
public sealed class VehicleDocumentsHandler(IFleetDirectory fleet, IClock clock) : BookingValidationHandler
{
    protected override async Task<Result> CheckAsync(BookingValidationContext context, CancellationToken cancellationToken)
    {
        var invalid = await fleet.GetInvalidMandatoryDocumentsAsync(
            context.Vehicle.VehicleId, clock.LocalDate(context.PickupAt), clock.LocalDate(context.ReturnAt), cancellationToken);

        return invalid.Count == 0 ? Result.Success() : BookingErrors.VehicleDocumentsInvalid(invalid);
    }
}

/// <summary>
/// 3. Driver age and licence seniority on the local pickup date (default 21 y / 2 y; Premium 25 y / 3 y), category B.
/// A birthday counts from local midnight, not UTC midnight.
/// </summary>
public sealed class DriverEligibilityHandler(IClock clock) : BookingValidationHandler
{
    protected override Task<Result> CheckAsync(BookingValidationContext context, CancellationToken cancellationToken) =>
        Task.FromResult(Check(context));

    private Result Check(BookingValidationContext context)
    {
        var customer = context.Customer;
        if (customer.DateOfBirth is not { } dateOfBirth || customer.LicenseIssuedOn is not { } licenseIssuedOn)
        {
            return BookingErrors.DriverDataMissing;
        }

        var onDate = clock.LocalDate(context.PickupAt);
        var vehicleClass = context.Vehicle.Class;

        var minAge = context.Policy.MinAgeFor(vehicleClass);
        if (FullYears(dateOfBirth, onDate) < minAge)
        {
            return BookingErrors.DriverTooYoung(minAge, vehicleClass);
        }

        var minLicenseYears = context.Policy.MinLicenseYearsFor(vehicleClass);
        if (FullYears(licenseIssuedOn, onDate) < minLicenseYears)
        {
            return BookingErrors.LicenseTooRecent(minLicenseYears, vehicleClass);
        }

        var categories = (customer.LicenseCategory ?? string.Empty).Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        return categories.Any(c => c.StartsWith('B')) ? Result.Success() : BookingErrors.LicenseCategoryMissing;
    }

    internal static int FullYears(DateOnly from, DateOnly to)
    {
        var years = to.Year - from.Year;
        return from.AddYears(years) > to ? years - 1 : years;
    }
}

/// <summary>4. The client is not blacklisted (unpaid damage, non-payment, fraud).</summary>
public sealed class BlacklistHandler : BookingValidationHandler
{
    protected override Task<Result> CheckAsync(BookingValidationContext context, CancellationToken cancellationToken) =>
        Task.FromResult(context.Customer.IsBlacklisted ? Result.Failure(BookingErrors.CustomerBlacklisted) : Result.Success());
}

/// <summary>5. The client's documents were approved by an operator.</summary>
public sealed class CustomerDocumentsApprovedHandler : BookingValidationHandler
{
    protected override Task<Result> CheckAsync(BookingValidationContext context, CancellationToken cancellationToken) =>
        Task.FromResult(context.Customer.VerificationStatus == CustomerVerificationStatus.Approved
            ? Result.Success()
            : Result.Failure(BookingErrors.DocumentsNotApproved(context.Customer.VerificationStatus)));
}

/// <summary>6. The deposit can be pre-authorised (Payments).</summary>
public sealed class DepositCoverageHandler(IPaymentService payments) : BookingValidationHandler
{
    protected override async Task<Result> CheckAsync(BookingValidationContext context, CancellationToken cancellationToken)
    {
        if (context.Deposit <= 0)
        {
            return Result.Success();
        }

        var coverable = await payments.CanCoverDepositAsync(context.Customer.UserId, context.Deposit, context.Currency, cancellationToken);
        return coverable ? Result.Success() : BookingErrors.DepositNotCoverable(context.Deposit, context.Currency);
    }
}
