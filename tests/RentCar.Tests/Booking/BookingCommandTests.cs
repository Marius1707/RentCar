using NSubstitute;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Results;
using static RentCar.Tests.Booking.BookingTestHarness;

namespace RentCar.Tests.Booking;

public sealed class BookingCommandTests
{
    private readonly BookingTestHarness _h = new();

    // ---- Confirm + undo ----

    [Fact]
    public async Task Confirm_can_be_undone()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.PendingConfirmation));

        Assert.True((await _h.Invoker.ExecuteAsync(_h.Factory.Confirm(booking.Id))).IsSuccess);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);

        Assert.True((await _h.Invoker.UndoLastAsync(booking.Id)).IsSuccess);
        Assert.Equal(BookingStatus.PendingConfirmation, booking.Status);
        Assert.Single(booking.DomainEvents.OfType<BookingVehicleReleasedIntegrationEvent>());
    }

    // ---- Audit ----

    [Fact]
    public async Task Every_execution_is_audited_with_who_what_when_and_parameters()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.PendingConfirmation));

        await _h.Invoker.ExecuteAsync(_h.Factory.Reject(booking.Id, new ReasonRequest("Documente neclare")));

        var entry = Assert.Single(_h.Repository.Audit);
        Assert.Equal("RejectBooking", entry.Action);
        Assert.Equal(OperatorId, entry.PerformedBy);
        Assert.Equal("Operator", entry.PerformedByRole);
        Assert.Equal(Now, entry.PerformedAt);
        Assert.Contains("Documente neclare", entry.Parameters);
        Assert.True(entry.Succeeded);
    }

    [Fact]
    public async Task Failed_executions_are_audited_too()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Held));

        var result = await _h.Invoker.ExecuteAsync(_h.Factory.Confirm(booking.Id));

        Assert.Equal("Booking.InvalidTransition", result.Error.Code);
        var entry = Assert.Single(_h.Repository.Audit);
        Assert.False(entry.Succeeded);
        Assert.Equal("Booking.InvalidTransition", entry.ErrorCode);
    }

    [Fact]
    public async Task Undo_is_logged_and_only_the_last_action_can_be_undone()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.PendingConfirmation));
        await _h.Invoker.ExecuteAsync(_h.Factory.Confirm(booking.Id));

        await _h.Invoker.UndoLastAsync(booking.Id);
        var second = await _h.Invoker.UndoLastAsync(booking.Id);

        Assert.Equal("Booking.NothingToUndo", second.Error.Code);
        Assert.Equal([AuditEntryKind.Execute, AuditEntryKind.Undo], _h.Repository.Audit.Select(a => a.Kind));
        Assert.True(_h.Repository.Audit[0].IsUndone);
    }

    // ---- Reject (refund, not undoable) ----

    [Fact]
    public async Task Reject_refunds_automatically_and_cannot_be_undone()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.PendingConfirmation));

        await _h.Invoker.ExecuteAsync(_h.Factory.Reject(booking.Id, new ReasonRequest("Mașina nu e disponibilă")));

        Assert.Equal(BookingStatus.Rejected, booking.Status);
        Assert.Equal(1200m, booking.RefundedAmount);
        await _h.Payments.Received(1).RefundAsync(booking.Id, 1200m, "MDL", Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal("Booking.CannotUndo", (await _h.Invoker.UndoLastAsync(booking.Id)).Error.Code);
    }

    [Fact]
    public async Task Rejecting_a_booking_that_is_not_pending_refunds_nothing()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));

        Assert.True((await _h.Invoker.ExecuteAsync(_h.Factory.Reject(booking.Id, new ReasonRequest("x")))).IsFailure);
        await _h.Payments.DidNotReceiveWithAnyArgs().RefundAsync(default, default, default!, default!);
    }

    // ---- Extend + undo ----

    [Fact]
    public async Task Extend_charges_the_extension_and_undo_refunds_it()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        var originalReturn = booking.ReturnAt;

        var extended = await _h.Invoker.ExecuteAsync(_h.Factory.Extend(booking.Id, new ExtendBookingRequest(originalReturn.AddDays(1))));

        Assert.True(extended.IsSuccess, extended.IsFailure ? extended.Error.Message : null);
        Assert.Equal(originalReturn.AddDays(1), booking.ReturnAt);
        Assert.Equal(originalReturn.AddDays(1).AddHours(2), booking.BlockedUntil);
        Assert.Equal(1600m, booking.TotalPrice);
        Assert.Contains(booking.PriceLines, l => l.Description.StartsWith("Prelungire"));
        Assert.DoesNotContain(booking.PriceLines, l => l.Kind == "Deposit");
        await _h.Payments.Received(1).ChargeAsync(Arg.Is<ChargeRequest>(r => r.BookingId == booking.Id && r.CustomerId == CustomerId && r.Amount == 400m && r.Method == PaymentMethod.Card), Arg.Any<CancellationToken>());

        Assert.True((await _h.Invoker.UndoLastAsync(booking.Id)).IsSuccess);
        Assert.Equal(originalReturn, booking.ReturnAt);
        Assert.Equal(1200m, booking.TotalPrice);
        Assert.Single(booking.PriceLines);
        await _h.Payments.Received(1).RefundAsync(booking.Id, 400m, "MDL", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Extend_is_refused_with_alternatives_when_the_next_interval_is_taken()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        _h.Store(_h.BookingIn(BookingStatus.Confirmed, booking.VehicleId, booking.ReturnAt.AddHours(5)));
        var alternative = Vehicle(Guid.NewGuid()) with { RegistrationNumber = "ALT 001" };
        _h.Fleet.SearchVehiclesAsync(Arg.Any<FleetVehicleSearch>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FleetVehicleInfo>>([alternative]));

        var result = await _h.Invoker.ExecuteAsync(_h.Factory.Extend(booking.Id, new ExtendBookingRequest(booking.ReturnAt.AddDays(1))));

        Assert.Equal("Booking.VehicleNotAvailable", result.Error.Code);
        Assert.Contains("ALT 001", Assert.Single(result.Error.Details!["alternatives"]));
        await _h.Payments.DidNotReceiveWithAnyArgs().ChargeAsync(default!);
    }

    [Fact]
    public async Task Extending_a_booking_that_is_not_active_is_refused()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));

        var result = await _h.Invoker.ExecuteAsync(_h.Factory.Extend(booking.Id, new ExtendBookingRequest(booking.ReturnAt.AddDays(1))));

        Assert.Equal("Booking.InvalidTransition", result.Error.Code);
    }

    // ---- Reassign + undo ----

    [Fact]
    public async Task Reassign_moves_the_booking_and_undo_moves_it_back()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        var original = booking.VehicleId;
        var replacement = Guid.NewGuid();

        Assert.True((await _h.Invoker.ExecuteAsync(_h.Factory.Reassign(booking.Id, new ReassignVehicleRequest(replacement)))).IsSuccess);
        Assert.Equal(replacement, booking.VehicleId);
        Assert.Contains(booking.DomainEvents.OfType<BookingVehicleReleasedIntegrationEvent>(), e => e.VehicleId == original);
        Assert.Contains(booking.DomainEvents.OfType<BookingVehicleReservedIntegrationEvent>(), e => e.VehicleId == replacement);

        Assert.True((await _h.Invoker.UndoLastAsync(booking.Id)).IsSuccess);
        Assert.Equal(original, booking.VehicleId);
    }

    [Fact]
    public async Task Reassign_to_a_busy_vehicle_is_refused_by_the_vehicle_chain()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        var busy = Guid.NewGuid();
        _h.Store(_h.BookingIn(BookingStatus.Confirmed, busy, booking.PickupAt));

        var result = await _h.Invoker.ExecuteAsync(_h.Factory.Reassign(booking.Id, new ReassignVehicleRequest(busy)));

        Assert.Equal("Booking.VehicleNotAvailable", result.Error.Code);
    }

    [Fact]
    public async Task Reassign_to_another_class_is_refused()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        var premium = Guid.NewGuid();
        _h.Fleet.GetVehicleAsync(premium, Arg.Any<CancellationToken>()).Returns(Vehicle(premium, VehicleClass.Premium));

        Assert.Equal("Booking.ReassignMismatch", (await _h.Invoker.ExecuteAsync(_h.Factory.Reassign(booking.Id, new ReassignVehicleRequest(premium)))).Error.Code);
    }

    // ---- Cancellation policy ----

    [Theory]
    [InlineData(72, 0)]       // > 48 h: free
    [InlineData(48, 0)]       // exactly 48 h: still free
    [InlineData(47.9, 600)]   // 48–24 h: 50%
    [InlineData(24, 600)]
    [InlineData(23.9, 1200)]  // < 24 h: 100%
    [InlineData(1, 1200)]
    [InlineData(-2, 1200)]    // after the pickup time
    public async Task Cancellation_penalty_follows_the_time_left_before_pickup(double hoursBefore, decimal expectedPenalty)
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed, pickupAt: Now.AddDays(10)));
        _h.Clock.Now = booking.PickupAt.AddHours(-hoursBefore);

        await _h.Invoker.ExecuteAsync(_h.Factory.Cancel(booking.Id, new ReasonRequest("Schimbare de plan")));

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.Equal(expectedPenalty, booking.Charges.Where(c => c.Kind == BookingChargeKind.CancellationPenalty).Sum(c => c.Amount));
        Assert.Equal(1200m - expectedPenalty, booking.RefundedAmount);
    }

    [Fact]
    public async Task Cancellation_tiers_are_configurable_per_company()
    {
        var policy = BookingPolicy.CreateDefault(PartnerId);
        policy.Update(15, 120, 30, 100, [new(72, 0m), new(0, 20m)], 21, 2, 25, 3, 300, 2, 15, 59, 100, 250);
        _h.Repository.AddPolicy(policy);
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed, pickupAt: Now.AddDays(10)));
        _h.Clock.Now = booking.PickupAt.AddHours(-50);

        await _h.Invoker.ExecuteAsync(_h.Factory.Cancel(booking.Id, new ReasonRequest("x")));

        Assert.Equal(240m, booking.Charges.Single().Amount); // 20% of 1200
    }

    [Fact]
    public async Task Cancelling_an_unpaid_hold_costs_nothing()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Held));
        _h.Clock.Now = booking.PickupAt.AddHours(-1);

        await _h.Invoker.ExecuteAsync(_h.Factory.Cancel(booking.Id, new ReasonRequest("x")));

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.Empty(booking.Charges);
        await _h.Payments.DidNotReceiveWithAnyArgs().RefundAsync(default, default, default!, default!);
    }

    // ---- No-show ----

    [Fact]
    public async Task No_show_before_the_30_minute_tolerance_is_refused()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        _h.Clock.Now = booking.PickupAt.AddMinutes(29);

        var result = await _h.Invoker.ExecuteAsync(_h.Factory.MarkNoShow(booking.Id));

        Assert.Equal("Booking.NoShowTooEarly", result.Error.Code);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        await _h.Payments.DidNotReceiveWithAnyArgs().RefundAsync(default, default, default!, default!);
    }

    [Fact]
    public async Task No_show_after_the_tolerance_applies_the_penalty_and_releases_the_vehicle()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        _h.Clock.Now = booking.PickupAt.AddMinutes(30);

        var result = await _h.Invoker.ExecuteAsync(_h.Factory.MarkNoShow(booking.Id));

        Assert.True(result.IsSuccess);
        Assert.Equal(BookingStatus.NoShow, booking.Status);
        Assert.Equal(1200m, booking.Charges.Single(c => c.Kind == BookingChargeKind.NoShowPenalty).Amount);
        Assert.Single(booking.DomainEvents.OfType<BookingVehicleReleasedIntegrationEvent>());
        Assert.Equal("Booking.CannotUndo", (await _h.Invoker.UndoLastAsync(booking.Id)).Error.Code);
    }

    [Fact]
    public async Task No_show_penalty_percent_is_configurable()
    {
        var policy = BookingPolicy.CreateDefault(PartnerId);
        policy.Update(15, 120, 45, 50m, [new(48, 0m), new(0, 100m)], 21, 2, 25, 3, 300, 2, 15, 59, 100, 250);
        _h.Repository.AddPolicy(policy);
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));

        _h.Clock.Now = booking.PickupAt.AddMinutes(40);
        Assert.Equal("Booking.NoShowTooEarly", (await _h.Invoker.ExecuteAsync(_h.Factory.MarkNoShow(booking.Id))).Error.Code);

        _h.Clock.Now = booking.PickupAt.AddMinutes(45);
        await _h.Invoker.ExecuteAsync(_h.Factory.MarkNoShow(booking.Id));
        Assert.Equal(600m, booking.Charges.Single().Amount);
        Assert.Equal(600m, booking.RefundedAmount);
    }

    // ---- Hold expiration ----

    [Fact]
    public async Task Hold_expiration_job_expires_only_holds_older_than_15_minutes()
    {
        var old = _h.Store(_h.BookingIn(BookingStatus.Held));
        _h.Clock.Now = Now.AddMinutes(10);
        var fresh = _h.BookingIn(BookingStatus.Draft);
        fresh.Hold(_h.Clock.Now.UtcDateTime, 15, 120);
        _h.Store(fresh);
        var paid = _h.Store(_h.BookingIn(BookingStatus.PendingConfirmation));

        _h.Clock.Now = Now.AddMinutes(15);
        var expired = await new HoldExpirationService(_h.Repository, _h.Clock, Log<HoldExpirationService>()).ExpireDueHoldsAsync();

        Assert.Equal(1, expired);
        Assert.Equal(BookingStatus.Expired, old.Status);
        Assert.Equal(BookingStatus.Held, fresh.Status);
        Assert.Equal(BookingStatus.PendingConfirmation, paid.Status);
        Assert.False(old.State.BlocksVehicle);
    }

    [Fact]
    public void A_hold_cannot_be_expired_before_its_time()
    {
        var booking = _h.BookingIn(BookingStatus.Held);

        Assert.Equal("Booking.HoldNotYetExpired", booking.Expire(Now.AddMinutes(14)).Error.Code);
        Assert.True(booking.Expire(Now.AddMinutes(15)).IsSuccess);
    }
}
