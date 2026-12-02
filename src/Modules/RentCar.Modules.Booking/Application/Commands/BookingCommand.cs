using System.Text.Json;
using RentCar.Modules.Bookings.Application.Validation;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Application.Commands;

/// <summary>
/// COMMAND pattern (spec §12, #14). An operator action on a booking as an object: it can be executed,
/// audited (name + parameters) and — when it makes sense — undone using the state it captured.
/// </summary>
public interface IBookingCommand
{
    string Name { get; }

    Guid BookingId { get; }

    bool SupportsUndo { get; }

    string SerializeParameters();

    /// <summary>State captured by <see cref="ExecuteAsync"/> and needed by <see cref="UndoAsync"/> (JSON), or null.</summary>
    string? SerializeUndoState();

    Task<Result> ExecuteAsync(Booking booking, CancellationToken cancellationToken = default);

    Task<Result> UndoAsync(Booking booking, CancellationToken cancellationToken = default);
}

/// <summary>Services the commands use; one scoped bundle so commands stay plain objects.</summary>
public sealed class BookingCommandDependencies(
    IPaymentService payments,
    IPriceQuoteProvider pricing,
    ICustomerDirectory customers,
    IFleetDirectory fleet,
    IVehicleBookingValidator vehicleValidator,
    AvailabilityService availability,
    BookingPolicyProvider policies,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public IPaymentService Payments { get; } = payments;
    public IPriceQuoteProvider Pricing { get; } = pricing;
    public ICustomerDirectory Customers { get; } = customers;
    public IFleetDirectory Fleet { get; } = fleet;
    public IVehicleBookingValidator VehicleValidator { get; } = vehicleValidator;
    public AvailabilityService Availability { get; } = availability;
    public BookingPolicyProvider Policies { get; } = policies;
    public ICurrentUser CurrentUser { get; } = currentUser;
    public TimeProvider Time { get; } = timeProvider;

    public DateTime UtcNow => Time.GetUtcNow().UtcDateTime;
}

public sealed record NoParameters
{
    public static readonly NoParameters Instance = new();
}

public abstract class BookingCommand<TParameters>(Guid bookingId, TParameters parameters, BookingCommandDependencies deps) : IBookingCommand
{
    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public abstract string Name { get; }

    public Guid BookingId { get; } = bookingId;

    public virtual bool SupportsUndo => false;

    protected TParameters Parameters { get; } = parameters;

    protected BookingCommandDependencies Deps { get; } = deps;

    protected DateTime UtcNow => Deps.UtcNow;

    protected Guid ActorId => Deps.CurrentUser.UserId ?? Guid.Empty;

    public string SerializeParameters() => JsonSerializer.Serialize(Parameters, Json);

    public virtual string? SerializeUndoState() => null;

    public abstract Task<Result> ExecuteAsync(Booking booking, CancellationToken cancellationToken = default);

    public virtual Task<Result> UndoAsync(Booking booking, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Failure(BookingErrors.CannotUndo(Name)));

    protected static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Json) ?? throw new InvalidOperationException($"Cannot read {typeof(T).Name} from the audit log.");

    /// <summary>Refunds through Payments when there is something to refund.</summary>
    protected async Task<Result> RefundAsync(Booking booking, decimal amount, string reason, CancellationToken cancellationToken) =>
        amount > 0
            ? await Deps.Payments.RefundAsync(booking.Id, amount, booking.Currency, reason, cancellationToken)
            : Result.Success();
}
