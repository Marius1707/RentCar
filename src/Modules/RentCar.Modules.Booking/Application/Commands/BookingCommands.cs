using RentCar.Modules.Bookings.Application.Validation;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Application.Commands;

/// <summary>Operator confirms a paid booking. Undo: back to PendingConfirmation (vehicle released).</summary>
public sealed class ConfirmBookingCommand(Guid bookingId, BookingCommandDependencies deps)
    : BookingCommand<NoParameters>(bookingId, NoParameters.Instance, deps)
{
    public const string CommandName = "ConfirmBooking";

    public override string Name => CommandName;

    public override bool SupportsUndo => true;

    public override Task<Result> ExecuteAsync(Booking booking, CancellationToken cancellationToken = default) =>
        Task.FromResult(booking.Confirm(ActorId, UtcNow));

    public override Task<Result> UndoAsync(Booking booking, CancellationToken cancellationToken = default) =>
        Task.FromResult(booking.RevertConfirmation(UtcNow));
}

/// <summary>Operator rejects a paid booking; the client is refunded automatically. Not undoable (money returned).</summary>
public sealed class RejectBookingCommand(Guid bookingId, ReasonRequest parameters, BookingCommandDependencies deps)
    : BookingCommand<ReasonRequest>(bookingId, parameters, deps)
{
    public const string CommandName = "RejectBooking";

    public override string Name => CommandName;

    public override async Task<Result> ExecuteAsync(Booking booking, CancellationToken cancellationToken = default)
    {
        var allowed = booking.CanPerform(BookingAction.Reject);
        if (allowed.IsFailure) return allowed;

        var refund = booking.NetPaid;
        var refunded = await RefundAsync(booking, refund, $"Rejected: {Parameters.Reason}", cancellationToken);
        return refunded.IsFailure ? refunded : booking.Reject(Parameters.Reason, refund, UtcNow);
    }
}

/// <summary>
/// Cancels a booking (operator or the client itself). Penalty from the company policy by the time left
/// before pickup (default: free &gt;48 h, 50% 48–24 h, 100% &lt;24 h); the rest is refunded. Not undoable.
/// </summary>
public sealed class CancelBookingCommand(Guid bookingId, ReasonRequest parameters, BookingCommandDependencies deps)
    : BookingCommand<ReasonRequest>(bookingId, parameters, deps)
{
    public const string CommandName = "CancelBooking";

    public override string Name => CommandName;

    public override async Task<Result> ExecuteAsync(Booking booking, CancellationToken cancellationToken = default)
    {
        var allowed = booking.CanPerform(BookingAction.Cancel);
        if (allowed.IsFailure) return allowed;

        var policy = await Deps.Policies.GetAsync(booking.PartnerId, cancellationToken);
        var (penalty, refund) = CancellationCharges(booking, policy, UtcNow);

        var refunded = await RefundAsync(booking, refund, $"Cancelled: {Parameters.Reason}", cancellationToken);
        return refunded.IsFailure ? refunded : booking.Cancel(Parameters.Reason, penalty, refund, UtcNow);
    }

    /// <summary>Penalty on what was paid, by the time left before pickup; nothing paid → nothing charged.</summary>
    public static (decimal Penalty, decimal Refund) CancellationCharges(Booking booking, BookingPolicy policy, DateTime utcNow)
    {
        var paid = booking.NetPaid;
        if (paid <= 0)
        {
            return (0m, 0m);
        }

        var penalty = BookingMoney.Percent(paid, policy.CancellationPenaltyPercent(booking.PickupAt - utcNow));
        return (penalty, paid - penalty);
    }
}

/// <summary>Client did not show up within the tolerance after the pickup time (default 30 min). Penalty, rest refunded.</summary>
public sealed class MarkNoShowCommand(Guid bookingId, BookingCommandDependencies deps)
    : BookingCommand<NoParameters>(bookingId, NoParameters.Instance, deps)
{
    public const string CommandName = "MarkNoShow";

    public override string Name => CommandName;

    public override async Task<Result> ExecuteAsync(Booking booking, CancellationToken cancellationToken = default)
    {
        var allowed = booking.CanPerform(BookingAction.MarkNoShow);
        if (allowed.IsFailure) return allowed;

        var policy = await Deps.Policies.GetAsync(booking.PartnerId, cancellationToken);
        var allowedFrom = booking.NoShowAllowedFrom(policy.NoShowToleranceMinutes);
        if (UtcNow < allowedFrom)
        {
            return BookingErrors.NoShowTooEarly(allowedFrom);
        }

        var penalty = BookingMoney.Percent(booking.NetPaid, policy.NoShowPenaltyPercent);
        var refund = booking.NetPaid - penalty;

        var refunded = await RefundAsync(booking, refund, "No-show", cancellationToken);
        return refunded.IsFailure ? refunded : booking.MarkNoShow(policy.NoShowToleranceMinutes, penalty, refund, UtcNow);
    }
}

/// <summary>
/// Extends an active rental if the vehicle is free afterwards; otherwise proposes other vehicles of the same
/// class. The extension is priced by Pricing and charged. Undo: refund and restore the previous return time.
/// </summary>
public sealed class ExtendBookingCommand(Guid bookingId, ExtendBookingRequest parameters, BookingCommandDependencies deps)
    : BookingCommand<ExtendBookingRequest>(bookingId, parameters, deps)
{
    public const string CommandName = "ExtendBooking";

    public sealed record UndoData(DateTime PreviousReturnAt, decimal ExtensionPrice, int LineCount, decimal Charged);

    public override string Name => CommandName;

    public override bool SupportsUndo => true;

    public UndoData? Undo { get; private set; }

    public static ExtendBookingCommand Restore(BookingAuditEntry entry, BookingCommandDependencies deps) =>
        new(entry.BookingId, Deserialize<ExtendBookingRequest>(entry.Parameters), deps) { Undo = Deserialize<UndoData>(entry.UndoState!) };

    public override string? SerializeUndoState() => Undo is null ? null : System.Text.Json.JsonSerializer.Serialize(Undo, Json);

    public override async Task<Result> ExecuteAsync(Booking booking, CancellationToken cancellationToken = default)
    {
        var allowed = booking.CanPerform(BookingAction.Extend);
        if (allowed.IsFailure) return allowed;

        var newReturnAt = Parameters.NewReturnAt;
        if (newReturnAt <= booking.ReturnAt) return BookingErrors.ExtensionMustBeLater;

        var free = await Deps.Availability.IsVehicleFreeAsync(booking.VehicleId, booking.PickupAt, newReturnAt, booking.BufferMinutes, booking.Id, cancellationToken);
        if (!free)
        {
            var alternatives = await Deps.Availability.FindAlternativesAsync(booking, booking.ReturnAt, newReturnAt, cancellationToken);
            return BookingErrors.VehicleNotAvailable(new Dictionary<string, string[]>
            {
                ["alternatives"] = alternatives.Select(v => $"{v.VehicleId} | {v.Make} {v.Model} | {v.RegistrationNumber}").ToArray()
            });
        }

        var customer = await Deps.Customers.GetCustomerAsync(booking.CustomerId, cancellationToken);
        var quote = await Deps.Pricing.QuoteAsync(new PriceQuoteQuery(
            booking.PartnerId, booking.VehicleId, booking.ReturnAt, newReturnAt,
            booking.Extras.Select(e => new RentalExtraSelection(e.Type, e.Quantity)).ToList(),
            PromoCode: null, customer?.DateOfBirth, customer?.LoyaltyTier ?? LoyaltyTier.None, customer?.IsCorporate ?? false), cancellationToken);
        if (quote.IsFailure) return quote.Error;

        var price = quote.Value.Total;
        Guid? paymentId = null;
        if (price > 0)
        {
            var charged = await Deps.Payments.ChargeAsync(new ChargeRequest(
                booking.Id, booking.PartnerId, booking.CustomerId, price, booking.Currency, booking.PaymentMethod ?? PaymentMethod.Card,
                $"Extension until {newReturnAt:yyyy-MM-dd HH:mm}"), cancellationToken);
            if (charged.IsFailure) return charged.Error;
            paymentId = charged.Value.PaymentId;
        }

        var lines = quote.Value.Lines
            .Where(l => l.Kind != "Deposit")
            .Select(l => new BookingPriceLine(l.Kind, $"Prelungire: {l.Description}", l.Amount, l.Code))
            .ToList();

        var previous = booking.ReturnAt;
        var extended = booking.Extend(newReturnAt, price, lines, price, UtcNow);
        if (extended.IsSuccess)
        {
            Undo = new UndoData(previous, price, lines.Count, price);
        }

        return extended;
    }

    public override async Task<Result> UndoAsync(Booking booking, CancellationToken cancellationToken = default)
    {
        if (Undo is null) return BookingErrors.CannotUndo(Name);

        var allowed = booking.CanPerform(BookingAction.Extend);
        if (allowed.IsFailure) return allowed;

        var refunded = await RefundAsync(booking, Undo.Charged, "Extension undone", cancellationToken);
        return refunded.IsFailure
            ? refunded
            : booking.RevertExtension(Undo.PreviousReturnAt, Undo.ExtensionPrice, Undo.LineCount, Undo.Charged, UtcNow);
    }
}

/// <summary>
/// Moves the booking to another vehicle of the same company and class (e.g. the car went to service).
/// The new vehicle goes through the vehicle part of the validation chain. Undo: back to the previous vehicle.
/// </summary>
public sealed class ReassignVehicleCommand(Guid bookingId, ReassignVehicleRequest parameters, BookingCommandDependencies deps)
    : BookingCommand<ReassignVehicleRequest>(bookingId, parameters, deps)
{
    public const string CommandName = "ReassignVehicle";

    public sealed record UndoData(Guid PreviousVehicleId);

    public override string Name => CommandName;

    public override bool SupportsUndo => true;

    public UndoData? Undo { get; private set; }

    public static ReassignVehicleCommand Restore(BookingAuditEntry entry, BookingCommandDependencies deps) =>
        new(entry.BookingId, Deserialize<ReassignVehicleRequest>(entry.Parameters), deps) { Undo = Deserialize<UndoData>(entry.UndoState!) };

    public override string? SerializeUndoState() => Undo is null ? null : System.Text.Json.JsonSerializer.Serialize(Undo, Json);

    public override async Task<Result> ExecuteAsync(Booking booking, CancellationToken cancellationToken = default)
    {
        var previous = booking.VehicleId;
        var moved = await MoveToAsync(booking, Parameters.VehicleId, cancellationToken);
        if (moved.IsSuccess)
        {
            Undo = new UndoData(previous);
        }

        return moved;
    }

    public override Task<Result> UndoAsync(Booking booking, CancellationToken cancellationToken = default) =>
        Undo is null
            ? Task.FromResult(Result.Failure(BookingErrors.CannotUndo(Name)))
            : MoveToAsync(booking, Undo.PreviousVehicleId, cancellationToken);

    private async Task<Result> MoveToAsync(Booking booking, Guid vehicleId, CancellationToken cancellationToken)
    {
        var allowed = booking.CanPerform(BookingAction.Reassign);
        if (allowed.IsFailure) return allowed;

        var vehicle = await Deps.Fleet.GetVehicleAsync(vehicleId, cancellationToken);
        if (vehicle is null) return BookingErrors.VehicleNotFound(vehicleId);
        if (vehicle.PartnerId != booking.PartnerId || vehicle.Class != booking.VehicleClass) return BookingErrors.ReassignDifferentPartnerOrClass;

        var customer = await Deps.Customers.GetCustomerAsync(booking.CustomerId, cancellationToken);
        if (customer is null) return BookingErrors.CustomerNotFound;

        var policy = await Deps.Policies.GetAsync(booking.PartnerId, cancellationToken);
        var valid = await Deps.VehicleValidator.ValidateAsync(
            new BookingValidationContext(customer, vehicle, booking.PickupAt, booking.ReturnAt, policy, booking.DepositAmount, booking.Currency, booking.Id),
            cancellationToken);

        return valid.IsFailure ? valid : booking.ReassignVehicle(vehicleId, UtcNow);
    }
}
