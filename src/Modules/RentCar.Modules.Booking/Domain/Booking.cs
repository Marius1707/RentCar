using RentCar.Modules.Bookings.Domain.States;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Domain;

/// <summary>
/// Booking aggregate (spec §3) and CONTEXT of the State pattern: every status change is asked of the
/// current <see cref="BookingState"/>. Money is never moved here — the application layer charges/refunds
/// through IPaymentService and records the result on the booking.
/// </summary>
public sealed class Booking : AggregateRoot
{
    private List<BookingExtra> _extras = [];
    private List<BookingPriceLine> _priceLines = [];
    private readonly List<BookingCharge> _charges = [];

    private Booking()
    {
        // EF Core
    }

    private Booking(Guid customerId, Guid partnerId, Guid vehicleId, VehicleClass vehicleClass, Guid pickupLocationId, Guid returnLocationId)
    {
        CustomerId = customerId;
        PartnerId = partnerId;
        VehicleId = vehicleId;
        VehicleClass = vehicleClass;
        PickupLocationId = pickupLocationId;
        ReturnLocationId = returnLocationId;
        Status = BookingStatus.Draft;
    }

    // ---- Who / what / where / when ----

    public Guid CustomerId { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid VehicleId { get; private set; }

    public VehicleClass VehicleClass { get; private set; }

    public Guid PickupLocationId { get; private set; }

    public Guid ReturnLocationId { get; private set; }

    public bool IsOneWay => PickupLocationId != ReturnLocationId;

    public DateTime PickupAt { get; private set; }

    public DateTime ReturnAt { get; private set; }

    /// <summary>Preparation buffer after return (cleaning, inspection), from the company policy at booking time.</summary>
    public int BufferMinutes { get; private set; }

    /// <summary>ReturnAt + buffer. The vehicle is occupied on [PickupAt, BlockedUntil) — enforced by an exclusion constraint.</summary>
    public DateTime BlockedUntil { get; private set; }

    public BookingStatus Status { get; private set; }

    public DateTime? HoldExpiresAt { get; private set; }

    public IReadOnlyList<BookingExtra> Extras => _extras;

    public string? PromoCode { get; private set; }

    /// <summary>The booking this one was cloned from ("book the same again").</summary>
    public Guid? RebookedFromId { get; private set; }

    // ---- Price & money ----

    public string Currency { get; private set; } = "MDL";

    /// <summary>Rental price to pay (Pricing quote, extensions included).</summary>
    public decimal TotalPrice { get; private set; }

    public decimal DepositAmount { get; private set; }

    public IReadOnlyList<BookingPriceLine> PriceLines => _priceLines;

    public decimal PaidAmount { get; private set; }

    public decimal RefundedAmount { get; private set; }

    public decimal NetPaid => PaidAmount - RefundedAmount;

    public Guid? PaymentId { get; private set; }

    /// <summary>How the client paid (card, cash at the counter, bank transfer for B2B); reused for later charges.</summary>
    public PaymentMethod? PaymentMethod { get; private set; }

    /// <summary>Penalties and after-return fees.</summary>
    public IReadOnlyList<BookingCharge> Charges => _charges.AsReadOnly();

    // ---- Lifecycle data ----

    public string? CancellationReason { get; private set; }

    public string? RejectionReason { get; private set; }

    public DateTime? ConfirmedAt { get; private set; }

    public Guid? ConfirmedBy { get; private set; }

    public DateTime? ClosedAt { get; private set; }

    public Guid? ContractId { get; private set; }

    public string? ContractNumber { get; private set; }

    public Guid? DepositHoldId { get; private set; }

    public Guid? PickupInspectionId { get; private set; }

    public Guid? ReturnInspectionId { get; private set; }

    public DateTime? StartedAt { get; private set; }

    public int? PickupMileage { get; private set; }

    public int? PickupFuelLevel { get; private set; }

    public DateTime? ReturnedAt { get; private set; }

    public int? ReturnMileage { get; private set; }

    public int? ReturnFuelLevel { get; private set; }

    public BookingState State => BookingState.From(Status);

    /// <summary>Started 24 h periods (min 1), as Pricing charges them.</summary>
    public int ChargedDays => Math.Max(1, (int)Math.Ceiling((ReturnAt - PickupAt).TotalHours / 24));

    public bool HasExtra(ExtraType type) => _extras.Any(e => e.Type == type);

    // ---- Creation ----

    public static Booking CreateDraft(
        Guid customerId,
        Guid partnerId,
        Guid vehicleId,
        VehicleClass vehicleClass,
        Guid pickupLocationId,
        Guid returnLocationId,
        DateTime pickupAt,
        DateTime returnAt,
        IEnumerable<BookingExtra> extras,
        string? promoCode)
    {
        var booking = new Booking(customerId, partnerId, vehicleId, vehicleClass, pickupLocationId, returnLocationId)
        {
            PickupAt = pickupAt,
            ReturnAt = returnAt,
            BlockedUntil = returnAt,
            _extras = extras.ToList(),
            PromoCode = string.IsNullOrWhiteSpace(promoCode) ? null : promoCode.Trim().ToUpperInvariant()
        };
        return booking;
    }

    /// <summary>
    /// "Book the same again" (Prototype): a new Draft with the same client, vehicle, locations and extras,
    /// for a new interval. The promo code is not copied.
    /// </summary>
    public Booking CloneForRebooking(DateTime pickupAt, DateTime returnAt)
    {
        var clone = CreateDraft(CustomerId, PartnerId, VehicleId, VehicleClass, PickupLocationId, ReturnLocationId, pickupAt, returnAt,
            _extras.Select(e => new BookingExtra(e.Type, e.Quantity)), promoCode: null);
        clone.RebookedFromId = Id;
        return clone;
    }

    /// <summary>Stores the accepted price (Draft only).</summary>
    public Result ApplyQuote(string currency, decimal total, decimal deposit, IEnumerable<BookingPriceLine> lines)
    {
        if (Status != BookingStatus.Draft)
        {
            return BookingErrors.InvalidTransition(Status, BookingAction.Hold);
        }

        Currency = currency;
        TotalPrice = BookingMoney.Round(total);
        DepositAmount = BookingMoney.Round(deposit);
        _priceLines = lines.ToList();
        return Result.Success();
    }

    // ---- State transitions ----

    /// <summary>Asks the current state whether <paramref name="action"/> is allowed, without changing anything.</summary>
    public Result CanPerform(BookingAction action) => Ask(State, action);

    public Result Hold(DateTime utcNow, int holdMinutes, int bufferMinutes) =>
        Transition(BookingAction.Hold, utcNow, apply: () =>
        {
            HoldExpiresAt = utcNow.AddMinutes(holdMinutes);
            BufferMinutes = bufferMinutes;
            BlockedUntil = ReturnAt.AddMinutes(bufferMinutes);
        });

    /// <summary>
    /// Records the payment. A pending payment (cash at the counter, B2B bank transfer) also moves the booking on:
    /// Payments tracks the money until an operator confirms it.
    /// </summary>
    public Result MarkPaid(Guid paymentId, decimal amount, PaymentMethod method, DateTime utcNow) =>
        Transition(BookingAction.Pay, utcNow,
            guard: () => HoldExpiresAt is { } expires && utcNow > expires ? BookingErrors.HoldExpired : Result.Success(),
            apply: () =>
            {
                PaymentId = paymentId;
                PaymentMethod = method;
                PaidAmount += BookingMoney.Round(amount);
                HoldExpiresAt = null;
            });

    public Result Confirm(Guid operatorId, DateTime utcNow) =>
        Transition(BookingAction.Confirm, utcNow, apply: () =>
        {
            ConfirmedAt = utcNow;
            ConfirmedBy = operatorId;
            Raise(new BookingVehicleReservedIntegrationEvent(Id, VehicleId, PickupAt, ReturnAt, utcNow));
            Raise(new BookingConfirmedIntegrationEvent(
                Id, PartnerId, CustomerId, VehicleId, PickupLocationId, ReturnLocationId, PickupAt, ReturnAt, Currency, TotalPrice, DepositAmount,
                RentalLines(_priceLines),
                _extras.Select(e => new RentalExtraSelection(e.Type, e.Quantity)).ToList(),
                utcNow));
        });

    /// <summary>Undo of a confirmation: back to PendingConfirmation, the vehicle is released.</summary>
    public Result RevertConfirmation(DateTime utcNow) =>
        Transition(BookingAction.RevertConfirmation, utcNow, apply: () =>
        {
            ConfirmedAt = null;
            ConfirmedBy = null;
            Raise(new BookingVehicleReleasedIntegrationEvent(Id, VehicleId, "Confirmation undone", utcNow));
            Raise(new BookingWithdrawnIntegrationEvent(Id, "Confirmation undone", utcNow));
        });

    public Result Reject(string reason, decimal refunded, DateTime utcNow) =>
        Transition(BookingAction.Reject, utcNow, apply: () =>
        {
            RejectionReason = reason;
            RefundedAmount += BookingMoney.Round(refunded);
            ClosedAt = utcNow;
        });

    public Result Cancel(string reason, decimal penalty, decimal refunded, DateTime utcNow)
    {
        var wasConfirmed = Status == BookingStatus.Confirmed;
        return Transition(BookingAction.Cancel, utcNow, apply: () =>
        {
            CancellationReason = reason;
            if (penalty > 0)
            {
                AddPenalty(BookingChargeKind.CancellationPenalty, "Penalizare anulare", penalty, utcNow);
            }

            RefundedAmount += BookingMoney.Round(refunded);
            ClosedAt = utcNow;
            if (wasConfirmed)
            {
                Raise(new BookingVehicleReleasedIntegrationEvent(Id, VehicleId, "Cancelled", utcNow));
                Raise(new BookingWithdrawnIntegrationEvent(Id, $"Cancelled: {reason}", utcNow));
            }
        });
    }

    public Result MarkNoShow(int toleranceMinutes, decimal penalty, decimal refunded, DateTime utcNow) =>
        Transition(BookingAction.MarkNoShow, utcNow,
            guard: () => utcNow < NoShowAllowedFrom(toleranceMinutes) ? BookingErrors.NoShowTooEarly(NoShowAllowedFrom(toleranceMinutes)) : Result.Success(),
            apply: () =>
            {
                if (penalty > 0)
                {
                    AddPenalty(BookingChargeKind.NoShowPenalty, "Penalizare neprezentare", penalty, utcNow);
                }

                RefundedAmount += BookingMoney.Round(refunded);
                ClosedAt = utcNow;
                Raise(new BookingVehicleReleasedIntegrationEvent(Id, VehicleId, "No-show", utcNow));
                Raise(new BookingWithdrawnIntegrationEvent(Id, "No-show", utcNow));
            });

    public DateTime NoShowAllowedFrom(int toleranceMinutes) => PickupAt.AddMinutes(toleranceMinutes);

    public bool IsHoldExpired(DateTime utcNow) => Status == BookingStatus.Held && HoldExpiresAt is { } expires && utcNow >= expires;

    public Result Expire(DateTime utcNow) =>
        Transition(BookingAction.Expire, utcNow,
            guard: () => IsHoldExpired(utcNow) ? Result.Success() : BookingErrors.HoldNotYetExpired,
            apply: () =>
            {
                HoldExpiresAt = null;
                ClosedAt = utcNow;
            });

    public Result Start(RentalContractInfo contract, Guid depositHoldId, InspectionReport pickupInspection, DateTime utcNow) =>
        Transition(BookingAction.Start, utcNow, apply: () =>
        {
            ContractId = contract.ContractId;
            ContractNumber = contract.Number;
            DepositHoldId = depositHoldId;
            PickupInspectionId = pickupInspection.InspectionId;
            PickupMileage = pickupInspection.Condition.Mileage;
            PickupFuelLevel = pickupInspection.Condition.FuelLevelPercent;
            StartedAt = utcNow;
            Raise(new BookingRentalStartedIntegrationEvent(Id, VehicleId, pickupInspection.Condition.Mileage, utcNow));
        });

    public Result Complete(InspectionReport returnInspection, IEnumerable<BookingCharge> fees, DateTime utcNow) =>
        Transition(BookingAction.Complete, utcNow, apply: () =>
        {
            ReturnInspectionId = returnInspection.InspectionId;
            ReturnMileage = returnInspection.Condition.Mileage;
            ReturnFuelLevel = returnInspection.Condition.FuelLevelPercent;
            ReturnedAt = utcNow;
            ClosedAt = utcNow;
            _charges.AddRange(fees);
            Raise(new BookingRentalCompletedIntegrationEvent(
                Id, VehicleId, returnInspection.Condition.Mileage, !returnInspection.HasSevereDamage, utcNow,
                PartnerId, CustomerId, Currency, TotalPrice, PickupAt, ReturnAt,
                RentalLines(_priceLines),
                fees.Select(f => new BookingLine(f.Kind.ToString(), f.Description, f.Amount)).ToList()));
        });

    private void AddPenalty(BookingChargeKind kind, string description, decimal amount, DateTime utcNow)
    {
        var charge = new BookingCharge(kind, description, amount);
        _charges.Add(charge);
        Raise(new BookingPenaltyChargedIntegrationEvent(Id, PartnerId, CustomerId, kind.ToString(), description, charge.Amount, Currency, utcNow));
    }

    /// <summary>Extends an active rental; the extension price and its lines are added to the booking.</summary>
    public Result Extend(DateTime newReturnAt, decimal extensionPrice, IEnumerable<BookingPriceLine> extensionLines, decimal paid, DateTime utcNow) =>
        Transition(BookingAction.Extend, utcNow,
            guard: () => newReturnAt > ReturnAt ? Result.Success() : BookingErrors.ExtensionMustBeLater,
            apply: () =>
            {
                var previousReturnAt = ReturnAt;
                var lines = extensionLines.ToList();
                ReturnAt = newReturnAt;
                BlockedUntil = newReturnAt.AddMinutes(BufferMinutes);
                TotalPrice += BookingMoney.Round(extensionPrice);
                _priceLines.AddRange(lines);
                PaidAmount += BookingMoney.Round(paid);
                Raise(new BookingExtendedIntegrationEvent(
                    Id, previousReturnAt, newReturnAt, BookingMoney.Round(extensionPrice), TotalPrice, Currency, RentalLines(lines), IsReverted: false, utcNow));
            });

    /// <summary>Undo of an extension: restores the previous return time and price; the refund is recorded.</summary>
    public Result RevertExtension(DateTime previousReturnAt, decimal extensionPrice, int extensionLineCount, decimal refunded, DateTime utcNow) =>
        Transition(BookingAction.Extend, utcNow,
            guard: () => previousReturnAt < ReturnAt ? Result.Success() : BookingErrors.ExtensionMustBeLater,
            apply: () =>
            {
                var extendedReturnAt = ReturnAt;
                ReturnAt = previousReturnAt;
                BlockedUntil = previousReturnAt.AddMinutes(BufferMinutes);
                TotalPrice -= BookingMoney.Round(extensionPrice);
                _priceLines.RemoveRange(Math.Max(0, _priceLines.Count - extensionLineCount), Math.Min(extensionLineCount, _priceLines.Count));
                RefundedAmount += BookingMoney.Round(refunded);
                Raise(new BookingExtendedIntegrationEvent(
                    Id, extendedReturnAt, previousReturnAt, -BookingMoney.Round(extensionPrice), TotalPrice, Currency,
                    [new BookingLine("ExtensionCancelled", "Anulare prelungire", -BookingMoney.Round(extensionPrice))], IsReverted: true, utcNow));
            });

    public Result ReassignVehicle(Guid newVehicleId, DateTime utcNow)
    {
        if (newVehicleId == VehicleId)
        {
            return BookingErrors.ReassignSameVehicle;
        }

        var previous = VehicleId;
        return Transition(BookingAction.Reassign, utcNow, apply: () =>
        {
            VehicleId = newVehicleId;
            if (Status == BookingStatus.Confirmed)
            {
                Raise(new BookingVehicleReleasedIntegrationEvent(Id, previous, "Reassigned to another vehicle", utcNow));
                Raise(new BookingVehicleReservedIntegrationEvent(Id, newVehicleId, PickupAt, ReturnAt, utcNow));
            }

            Raise(new BookingVehicleChangedIntegrationEvent(Id, previous, newVehicleId, utcNow));
        });
    }

    /// <summary>Price lines that are part of the rental price (the deposit is not).</summary>
    private static List<BookingLine> RentalLines(IEnumerable<BookingPriceLine> lines) =>
        lines.Where(l => l.Kind != "Deposit").Select(l => new BookingLine(l.Kind, l.Description, l.Amount, l.Code)).ToList();

    private Result Transition(BookingAction action, DateTime utcNow, Func<Result>? guard = null, Action? apply = null)
    {
        var current = State;
        var next = Next(current, action);
        if (next.IsFailure)
        {
            return next;
        }

        var guarded = guard?.Invoke() ?? Result.Success();
        if (guarded.IsFailure)
        {
            return guarded;
        }

        apply?.Invoke();

        if (next.Value.Status != current.Status)
        {
            Status = next.Value.Status;
            Raise(new BookingStatusChangedDomainEvent(Id, PartnerId, CustomerId, current.Status, Status, action, utcNow));
            // For the other modules (notifications, reporting): through the outbox.
            Raise(new BookingStatusChangedIntegrationEvent(Id, PartnerId, CustomerId, VehicleId, current.Status.ToString(), Status.ToString(),
                Status switch
                {
                    BookingStatus.Cancelled => CancellationReason,
                    BookingStatus.Rejected => RejectionReason,
                    _ => null
                },
                PickupAt, ReturnAt, TotalPrice, Currency, utcNow,
                VehicleClass.ToString(), PickupLocationId, ReturnLocationId, PaidAmount, RefundedAmount));
        }

        return Result.Success();
    }

    private Result Ask(BookingState state, BookingAction action) => Next(state, action);

    private Result<BookingState> Next(BookingState state, BookingAction action) => action switch
    {
        BookingAction.Hold => state.Hold(this),
        BookingAction.Pay => state.Pay(this),
        BookingAction.Confirm => state.Confirm(this),
        BookingAction.RevertConfirmation => state.RevertConfirmation(this),
        BookingAction.Reject => state.Reject(this),
        BookingAction.Cancel => state.Cancel(this),
        BookingAction.MarkNoShow => state.MarkNoShow(this),
        BookingAction.Expire => state.Expire(this),
        BookingAction.Start => state.Start(this),
        BookingAction.Complete => state.Complete(this),
        BookingAction.Extend => state.Extend(this),
        BookingAction.Reassign => state.Reassign(this),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action.")
    };
}
