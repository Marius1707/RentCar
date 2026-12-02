using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Application.Validation;

/// <summary>Everything the validation handlers may look at.</summary>
/// <param name="ExcludeBookingId">The booking being changed (reassign), ignored by the overlap check.</param>
public sealed record BookingValidationContext(
    CustomerInfo Customer,
    FleetVehicleInfo Vehicle,
    DateTime PickupAt,
    DateTime ReturnAt,
    BookingPolicy Policy,
    decimal Deposit,
    string Currency,
    Guid? ExcludeBookingId = null);

public interface IBookingValidator
{
    Task<Result> ValidateAsync(BookingValidationContext context, CancellationToken cancellationToken = default);
}

/// <summary>
/// CHAIN OF RESPONSIBILITY (spec §12, #12). Each handler checks one rule; on success it passes the request
/// to the next handler, on failure it stops the chain and returns its error. The order is not hard-coded:
/// it is set where the chain is linked, in the module's DI registration (<see cref="BookingValidationChain.Link"/>).
/// </summary>
public abstract class BookingValidationHandler : IBookingValidator
{
    private BookingValidationHandler? _next;

    /// <summary>Sets the next handler and returns it, so links can be chained: a.SetNext(b).SetNext(c).</summary>
    public BookingValidationHandler SetNext(BookingValidationHandler next)
    {
        _next = next;
        return next;
    }

    public async Task<Result> ValidateAsync(BookingValidationContext context, CancellationToken cancellationToken = default)
    {
        var result = await CheckAsync(context, cancellationToken);
        if (result.IsFailure || _next is null)
        {
            return result;
        }

        return await _next.ValidateAsync(context, cancellationToken);
    }

    protected abstract Task<Result> CheckAsync(BookingValidationContext context, CancellationToken cancellationToken);
}

public static class BookingValidationChain
{
    /// <summary>Links the handlers in the given order and returns the head of the chain.</summary>
    public static IBookingValidator Link(params BookingValidationHandler[] handlers)
    {
        if (handlers.Length == 0)
        {
            throw new ArgumentException("A validation chain needs at least one handler.", nameof(handlers));
        }

        for (var i = 0; i < handlers.Length - 1; i++)
        {
            handlers[i].SetNext(handlers[i + 1]);
        }

        return handlers[0];
    }
}

/// <summary>Marker for the vehicle-only chain (availability + documents), used when reassigning a vehicle.</summary>
public interface IVehicleBookingValidator : IBookingValidator;

internal sealed class VehicleBookingValidator(IBookingValidator head) : IVehicleBookingValidator
{
    public Task<Result> ValidateAsync(BookingValidationContext context, CancellationToken cancellationToken = default) =>
        head.ValidateAsync(context, cancellationToken);
}
