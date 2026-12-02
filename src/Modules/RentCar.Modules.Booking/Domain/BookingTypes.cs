using RentCar.Shared.Events;

namespace RentCar.Modules.Bookings.Domain;

/// <summary>Persisted status. Behaviour for each value lives in a <see cref="States.BookingState"/> class.</summary>
public enum BookingStatus
{
    Draft,
    Held,
    PendingConfirmation,
    Confirmed,
    Active,
    Completed,
    Cancelled,
    Rejected,
    NoShow,
    Expired
}

/// <summary>Everything that can be asked of a booking; each state accepts a subset.</summary>
public enum BookingAction
{
    Hold,
    Pay,
    Confirm,
    RevertConfirmation,
    Reject,
    Cancel,
    MarkNoShow,
    Expire,
    Start,
    Complete,
    Extend,
    Reassign
}

public enum BookingChargeKind
{
    CancellationPenalty,
    NoShowPenalty,
    ExtraKm,
    Fuel,
    LateReturn,
    Cleaning,
    Damage,
    TrafficFine
}

public static class BookingStatuses
{
    /// <summary>Statuses that occupy the vehicle (enforced by the PostgreSQL exclusion constraint).</summary>
    public static readonly IReadOnlyList<BookingStatus> Blocking =
        [BookingStatus.Held, BookingStatus.PendingConfirmation, BookingStatus.Confirmed, BookingStatus.Active];
}

/// <summary>An extra chosen by the client (one-way drop-off and young-driver fee are added by Pricing).</summary>
public sealed class BookingExtra
{
    private BookingExtra()
    {
        // EF Core
    }

    public BookingExtra(ExtraType type, int quantity)
    {
        Type = type;
        Quantity = quantity;
    }

    public ExtraType Type { get; private set; }

    public int Quantity { get; private set; }
}

/// <summary>A line of the price accepted at booking time (copied from the Pricing quote).</summary>
public sealed class BookingPriceLine
{
    private BookingPriceLine()
    {
        // EF Core
    }

    public BookingPriceLine(string kind, string description, decimal amount, string? code = null)
    {
        Kind = kind;
        Description = description;
        Amount = amount;
        Code = code;
    }

    public string Kind { get; private set; } = null!;

    public string Description { get; private set; } = null!;

    public decimal Amount { get; private set; }

    /// <summary>For an extra line: the <see cref="ExtraType"/> name (Reporting: revenue per extra).</summary>
    public string? Code { get; private set; }
}

/// <summary>A penalty or an after-return fee.</summary>
public sealed class BookingCharge
{
    private BookingCharge()
    {
        // EF Core
    }

    public BookingCharge(BookingChargeKind kind, string description, decimal amount)
    {
        Kind = kind;
        Description = description;
        Amount = BookingMoney.Round(amount);
    }

    public BookingChargeKind Kind { get; private set; }

    public string Description { get; private set; } = null!;

    public decimal Amount { get; private set; }
}

/// <summary>2 decimals, half away from zero — same rule as Pricing.</summary>
public static class BookingMoney
{
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static decimal Percent(decimal amount, decimal percent) => Round(amount * percent / 100m);
}

public sealed record BookingStatusChangedDomainEvent(
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    BookingStatus From,
    BookingStatus To,
    BookingAction Action,
    DateTime OccurredOnUtc) : IDomainEvent;
