using RentCar.Modules.Bookings.Domain;
using RentCar.Modules.Bookings.Domain.States;
using static RentCar.Tests.Booking.BookingTestHarness;

namespace RentCar.Tests.Booking;

public sealed class BookingStateTests
{
    private readonly BookingTestHarness _h = new();

    /// <summary>Allowed actions per state (spec §3). Everything else must be rejected.</summary>
    private static readonly Dictionary<BookingStatus, BookingAction[]> Allowed = new()
    {
        [BookingStatus.Draft] = [BookingAction.Hold],
        [BookingStatus.Held] = [BookingAction.Pay, BookingAction.Cancel, BookingAction.Expire, BookingAction.Reassign],
        [BookingStatus.PendingConfirmation] = [BookingAction.Confirm, BookingAction.Reject, BookingAction.Cancel, BookingAction.Reassign],
        [BookingStatus.Confirmed] = [BookingAction.Start, BookingAction.Cancel, BookingAction.MarkNoShow, BookingAction.RevertConfirmation, BookingAction.Reassign],
        [BookingStatus.Active] = [BookingAction.Complete, BookingAction.Extend],
        [BookingStatus.Completed] = [],
        [BookingStatus.Cancelled] = [],
        [BookingStatus.Rejected] = [],
        [BookingStatus.NoShow] = [],
        [BookingStatus.Expired] = [],
    };

    public static TheoryData<BookingStatus, BookingAction, bool> Matrix()
    {
        var data = new TheoryData<BookingStatus, BookingAction, bool>();
        foreach (var status in Enum.GetValues<BookingStatus>())
        foreach (var action in Enum.GetValues<BookingAction>())
        {
            data.Add(status, action, Allowed[status].Contains(action));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Each_state_allows_only_its_transitions(BookingStatus status, BookingAction action, bool expected)
    {
        var booking = _h.BookingIn(status);

        var result = booking.CanPerform(action);

        Assert.Equal(expected, result.IsSuccess);
        if (!expected)
        {
            Assert.Equal("Booking.InvalidTransition", result.Error.Code);
        }
    }

    [Theory]
    [InlineData(BookingStatus.Draft, typeof(DraftState))]
    [InlineData(BookingStatus.Held, typeof(HeldState))]
    [InlineData(BookingStatus.PendingConfirmation, typeof(PendingConfirmationState))]
    [InlineData(BookingStatus.Confirmed, typeof(ConfirmedState))]
    [InlineData(BookingStatus.Active, typeof(ActiveState))]
    [InlineData(BookingStatus.Completed, typeof(CompletedState))]
    [InlineData(BookingStatus.Cancelled, typeof(CancelledState))]
    [InlineData(BookingStatus.Rejected, typeof(RejectedState))]
    [InlineData(BookingStatus.NoShow, typeof(NoShowState))]
    [InlineData(BookingStatus.Expired, typeof(ExpiredState))]
    public void Every_status_has_its_own_state_class(BookingStatus status, Type stateType) =>
        Assert.IsType(stateType, BookingState.From(status));

    [Fact]
    public void Happy_path_emits_a_status_event_for_every_step()
    {
        var booking = _h.BookingIn(BookingStatus.Draft);

        booking.Hold(Now, 15, 120);
        booking.MarkPaid(Guid.NewGuid(), 1200m, PaymentMethod.Card, Now);
        booking.Confirm(OperatorId, Now);
        booking.Start(new RentalContractInfo(Guid.NewGuid(), "CTR"), Guid.NewGuid(), Report(1000, 100), booking.PickupAt);
        booking.Complete(Report(1800, 100), [], booking.ReturnAt);

        Assert.Equal(
            [BookingStatus.Held, BookingStatus.PendingConfirmation, BookingStatus.Confirmed, BookingStatus.Active, BookingStatus.Completed],
            booking.DomainEvents.OfType<BookingStatusChangedDomainEvent>().Select(e => e.To));
    }

    [Fact]
    public void Fleet_is_told_about_reserve_start_and_return()
    {
        var booking = _h.BookingIn(BookingStatus.PendingConfirmation);

        booking.Confirm(OperatorId, Now);
        booking.Start(new RentalContractInfo(Guid.NewGuid(), "CTR"), Guid.NewGuid(), Report(1000, 100), booking.PickupAt);
        booking.Complete(Report(1800, 100), [], booking.ReturnAt);

        Assert.Single(booking.DomainEvents.OfType<BookingVehicleReservedIntegrationEvent>());
        Assert.Equal(1000, Assert.Single(booking.DomainEvents.OfType<BookingRentalStartedIntegrationEvent>()).Mileage);
        var completed = Assert.Single(booking.DomainEvents.OfType<BookingRentalCompletedIntegrationEvent>());
        Assert.True(completed.ReturnInspectionPassed);
        Assert.Equal(1800, completed.Mileage);
    }

    [Fact]
    public void Return_with_severe_new_damage_tells_fleet_the_inspection_failed_a_minor_one_does_not()
    {
        var severe = _h.BookingIn(BookingStatus.Active);
        var minor = _h.BookingIn(BookingStatus.Active);
        var damage = new DamageFinding("Zgârietură ușă", 300m);

        severe.Complete(Report(1800, 100, true, damage) with { HasSevereDamage = true }, [], severe.ReturnAt);
        minor.Complete(Report(1800, 100, true, damage), [], minor.ReturnAt);

        Assert.False(Assert.Single(severe.DomainEvents.OfType<BookingRentalCompletedIntegrationEvent>()).ReturnInspectionPassed);
        Assert.True(Assert.Single(minor.DomainEvents.OfType<BookingRentalCompletedIntegrationEvent>()).ReturnInspectionPassed);
    }

    [Fact]
    public void Cancelling_a_confirmed_booking_releases_the_vehicle_but_cancelling_a_held_one_does_not()
    {
        var confirmed = _h.BookingIn(BookingStatus.Confirmed);
        var held = _h.BookingIn(BookingStatus.Held);

        confirmed.Cancel("x", 0, 0, Now);
        held.Cancel("x", 0, 0, Now);

        Assert.Single(confirmed.DomainEvents.OfType<BookingVehicleReleasedIntegrationEvent>());
        Assert.Empty(held.DomainEvents.OfType<BookingVehicleReleasedIntegrationEvent>());
    }

    [Fact]
    public void Hold_blocks_the_vehicle_until_return_plus_buffer()
    {
        var booking = _h.BookingIn(BookingStatus.Held);

        Assert.Equal(Now.AddMinutes(15), booking.HoldExpiresAt);
        Assert.Equal(booking.ReturnAt.AddHours(2), booking.BlockedUntil);
        Assert.True(booking.State.BlocksVehicle);
    }

    [Fact]
    public void Paying_after_the_hold_expired_is_rejected()
    {
        var booking = _h.BookingIn(BookingStatus.Held);

        var result = booking.MarkPaid(Guid.NewGuid(), 1200m, PaymentMethod.Card, Now.AddMinutes(16));

        Assert.Equal("Booking.HoldExpired", result.Error.Code);
        Assert.Equal(BookingStatus.Held, booking.Status);
    }

    [Fact]
    public void Rebooking_clones_vehicle_locations_and_extras_into_a_new_draft()
    {
        var source = BookingTestData.WithExtras(_h);

        var clone = source.CloneForRebooking(Now.AddDays(20), Now.AddDays(22));

        Assert.Equal(BookingStatus.Draft, clone.Status);
        Assert.NotEqual(source.Id, clone.Id);
        Assert.Equal(source.Id, clone.RebookedFromId);
        Assert.Equal(source.VehicleId, clone.VehicleId);
        Assert.Equal(source.Extras.Select(e => (e.Type, e.Quantity)), clone.Extras.Select(e => (e.Type, e.Quantity)));
        Assert.Null(clone.PromoCode);
    }
}

internal static class BookingTestData
{
    public static Modules.Bookings.Domain.Booking WithExtras(BookingTestHarness h) =>
        Modules.Bookings.Domain.Booking.CreateDraft(CustomerId, PartnerId, Guid.NewGuid(), VehicleClass.Compact, LocationId, LocationId,
            Now.AddDays(3), Now.AddDays(5), [new BookingExtra(ExtraType.Gps, 1), new BookingExtra(ExtraType.ChildSeat, 2)], "SUMMER10");
}
