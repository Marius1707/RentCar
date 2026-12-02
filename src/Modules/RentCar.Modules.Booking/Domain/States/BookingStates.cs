
using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Domain.States;

/// <summary>
/// STATE pattern (spec §12, #10) for bookings, same shape as Fleet's vehicle states.
/// Each status is a class; a state overrides only the actions it allows and returns the next state.
/// Methods are pure (no data changes), so <see cref="Booking.CanPerform"/> can ask "is this allowed?"
/// before money moves.
/// </summary>
public abstract class BookingState
{
    public abstract BookingStatus Status { get; }

    /// <summary>Whether the booking occupies its vehicle in this state.</summary>
    public virtual bool BlocksVehicle => false;

    public virtual Result<BookingState> Hold(Booking booking) => NotAllowed(BookingAction.Hold);

    public virtual Result<BookingState> Pay(Booking booking) => NotAllowed(BookingAction.Pay);

    public virtual Result<BookingState> Confirm(Booking booking) => NotAllowed(BookingAction.Confirm);

    public virtual Result<BookingState> RevertConfirmation(Booking booking) => NotAllowed(BookingAction.RevertConfirmation);

    public virtual Result<BookingState> Reject(Booking booking) => NotAllowed(BookingAction.Reject);

    public virtual Result<BookingState> Cancel(Booking booking) => NotAllowed(BookingAction.Cancel);

    public virtual Result<BookingState> MarkNoShow(Booking booking) => NotAllowed(BookingAction.MarkNoShow);

    public virtual Result<BookingState> Expire(Booking booking) => NotAllowed(BookingAction.Expire);

    public virtual Result<BookingState> Start(Booking booking) => NotAllowed(BookingAction.Start);

    public virtual Result<BookingState> Complete(Booking booking) => NotAllowed(BookingAction.Complete);

    public virtual Result<BookingState> Extend(Booking booking) => NotAllowed(BookingAction.Extend);

    public virtual Result<BookingState> Reassign(Booking booking) => NotAllowed(BookingAction.Reassign);

    public static BookingState From(BookingStatus status) => status switch
    {
        BookingStatus.Draft => new DraftState(),
        BookingStatus.Held => new HeldState(),
        BookingStatus.PendingConfirmation => new PendingConfirmationState(),
        BookingStatus.Confirmed => new ConfirmedState(),
        BookingStatus.Active => new ActiveState(),
        BookingStatus.Completed => new CompletedState(),
        BookingStatus.Cancelled => new CancelledState(),
        BookingStatus.Rejected => new RejectedState(),
        BookingStatus.NoShow => new NoShowState(),
        BookingStatus.Expired => new ExpiredState(),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown booking status.")
    };

    protected Result<BookingState> NotAllowed(BookingAction action) => BookingErrors.InvalidTransition(Status, action);
}

/// <summary>Being built (priced and validated), not yet stored. Draft → Held.</summary>
public sealed class DraftState : BookingState
{
    public override BookingStatus Status => BookingStatus.Draft;

    public override Result<BookingState> Hold(Booking booking) => new HeldState();
}

/// <summary>Vehicle blocked for 15 minutes while the client pays. Held → PendingConfirmation | Cancelled | Expired.</summary>
public sealed class HeldState : BookingState
{
    public override BookingStatus Status => BookingStatus.Held;

    public override bool BlocksVehicle => true;

    public override Result<BookingState> Pay(Booking booking) => new PendingConfirmationState();

    public override Result<BookingState> Cancel(Booking booking) => new CancelledState();

    public override Result<BookingState> Expire(Booking booking) => new ExpiredState();

    public override Result<BookingState> Reassign(Booking booking) => this;
}

/// <summary>Paid, waiting for the operator. → Confirmed | Rejected (refund) | Cancelled.</summary>
public sealed class PendingConfirmationState : BookingState
{
    public override BookingStatus Status => BookingStatus.PendingConfirmation;

    public override bool BlocksVehicle => true;

    public override Result<BookingState> Confirm(Booking booking) => new ConfirmedState();

    public override Result<BookingState> Reject(Booking booking) => new RejectedState();

    public override Result<BookingState> Cancel(Booking booking) => new CancelledState();

    public override Result<BookingState> Reassign(Booking booking) => this;
}

/// <summary>Confirmed by the operator. → Active (handover) | Cancelled | NoShow; undo → PendingConfirmation.</summary>
public sealed class ConfirmedState : BookingState
{
    public override BookingStatus Status => BookingStatus.Confirmed;

    public override bool BlocksVehicle => true;

    public override Result<BookingState> Start(Booking booking) => new ActiveState();

    public override Result<BookingState> Cancel(Booking booking) => new CancelledState();

    public override Result<BookingState> MarkNoShow(Booking booking) => new NoShowState();

    public override Result<BookingState> RevertConfirmation(Booking booking) => new PendingConfirmationState();

    public override Result<BookingState> Reassign(Booking booking) => this;
}

/// <summary>Rental in progress. → Completed; can be extended.</summary>
public sealed class ActiveState : BookingState
{
    public override BookingStatus Status => BookingStatus.Active;

    public override bool BlocksVehicle => true;

    public override Result<BookingState> Complete(Booking booking) => new CompletedState();

    public override Result<BookingState> Extend(Booking booking) => this;
}

public sealed class CompletedState : BookingState
{
    public override BookingStatus Status => BookingStatus.Completed;
}

public sealed class CancelledState : BookingState
{
    public override BookingStatus Status => BookingStatus.Cancelled;
}

public sealed class RejectedState : BookingState
{
    public override BookingStatus Status => BookingStatus.Rejected;
}

public sealed class NoShowState : BookingState
{
    public override BookingStatus Status => BookingStatus.NoShow;
}

public sealed class ExpiredState : BookingState
{
    public override BookingStatus Status => BookingStatus.Expired;
}
