using NSubstitute;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Domain;

using RentCar.Shared.Results;
using static RentCar.Tests.Booking.BookingTestHarness;

namespace RentCar.Tests.Booking;

public sealed class RentalFacadeTests
{
    private static readonly Guid ContractId = Guid.Parse("0193a1b2-0000-7000-8000-0000000000ee");

    private readonly BookingTestHarness _h = new();
    private readonly IRentalContractService _contracts = Substitute.For<IRentalContractService>();

    private readonly IInspectionService _inspections = Substitute.For<IInspectionService>();

    public RentalFacadeTests()
    {
        ContractIs(RentalContractStatus.Signed);
        // Inspections (tested on its own): reports the readings it is given, no new damage.
        _inspections.PerformPickupInspectionAsync(default, default, default!).ReturnsForAnyArgs(c =>
            Result.Success(new InspectionReport(Guid.NewGuid(), c.ArgAt<VehicleCondition>(2), [])));
        _inspections.PerformReturnInspectionAsync(default, default, default, default!).ReturnsForAnyArgs(c =>
            Result.Success(new InspectionReport(Guid.NewGuid(), c.ArgAt<VehicleCondition>(3), [])));
    }

    private void ContractIs(RentalContractStatus status, bool unsignedAddenda = false) =>
        _contracts.GetForBookingAsync(default).ReturnsForAnyArgs(new RentalContractSummary(ContractId, "CTR-2026-000001", status, 1, unsignedAddenda));

    /// <summary>Facade with substitutes for the Contracts and Inspections modules (each tested on its own).</summary>
    private RentalFacade FacadeWithStubs() => new(
        _h.Repository,
        _contracts,
        _h.Payments, // the real Payments module is tested separately
        _inspections,
        _h.Policies, _h.CurrentUser, _h.Clock, Log<RentalFacade>());

    [Fact]
    public async Task StartRental_with_a_signed_contract_takes_the_deposit_inspects_and_activates_the_booking()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        _h.Clock.Now = booking.PickupAt;

        var result = await FacadeWithStubs().StartRentalAsync(booking.Id, new StartRentalRequest(12_000, 90, null));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal(BookingStatus.Active, booking.Status);
        Assert.Equal(ContractId, booking.ContractId);
        Assert.Equal("CTR-2026-000001", booking.ContractNumber);
        Assert.NotNull(booking.DepositHoldId);
        Assert.NotNull(booking.PickupInspectionId);
        Assert.Equal(12_000, booking.PickupMileage);
        Assert.Equal(90, booking.PickupFuelLevel);
        Assert.Single(booking.DomainEvents.OfType<BookingRentalStartedIntegrationEvent>()); // → Fleet: Rented, Contracts: Active
        Assert.Equal("StartRental", Assert.Single(_h.Repository.Audit).Action);
    }

    [Fact]
    public async Task StartRental_on_a_booking_that_is_not_confirmed_does_nothing()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.PendingConfirmation));

        var result = await FacadeWithStubs().StartRentalAsync(booking.Id, new StartRentalRequest(1000, 100, null));

        Assert.Equal("Booking.InvalidTransition", result.Error.Code);
        await _contracts.DidNotReceiveWithAnyArgs().GetForBookingAsync(default);
    }

    [Theory]
    [InlineData(RentalContractStatus.Draft, false)]
    [InlineData(RentalContractStatus.PendingSignature, false)]
    [InlineData(RentalContractStatus.Signed, true)] // signed, but an addendum is not
    public async Task StartRental_requires_the_contract_and_its_addenda_to_be_signed(RentalContractStatus status, bool unsignedAddenda)
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        ContractIs(status, unsignedAddenda);

        var result = await FacadeWithStubs().StartRentalAsync(booking.Id, new StartRentalRequest(1000, 100, null));

        Assert.Equal("Booking.ContractNotSigned", result.Error.Code);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        await _h.Payments.DidNotReceiveWithAnyArgs().PreAuthorizeDepositAsync(default!);
    }

    [Fact]
    public async Task StartRental_waits_for_the_contract_to_be_generated()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        _contracts.GetForBookingAsync(default).ReturnsForAnyArgs((RentalContractSummary?)null);

        var result = await FacadeWithStubs().StartRentalAsync(booking.Id, new StartRentalRequest(1000, 100, null));

        Assert.Equal("Booking.ContractMissing", result.Error.Code);
    }

    [Fact]
    public async Task StartRental_refuses_the_handover_while_the_cash_payment_is_not_confirmed()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed, method: PaymentMethod.Cash));
        _h.Payments.GetUnconfirmedAmountAsync(booking.Id, PaymentMethod.Cash, Arg.Any<CancellationToken>()).Returns(1200m);

        var result = await FacadeWithStubs().StartRentalAsync(booking.Id, new StartRentalRequest(1000, 100, null));

        Assert.Equal("Booking.CashPaymentNotConfirmed", result.Error.Code);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        await _contracts.DidNotReceiveWithAnyArgs().GetForBookingAsync(default);
        await _h.Payments.DidNotReceiveWithAnyArgs().PreAuthorizeDepositAsync(default!);
    }

    [Fact]
    public async Task StartRental_hands_over_once_the_operator_confirmed_the_cash()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed, method: PaymentMethod.Cash));
        _h.Payments.GetUnconfirmedAmountAsync(booking.Id, PaymentMethod.Cash, Arg.Any<CancellationToken>()).Returns(0m);

        var result = await FacadeWithStubs().StartRentalAsync(booking.Id, new StartRentalRequest(1000, 100, null));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal(BookingStatus.Active, booking.Status);
    }

    [Fact]
    public async Task A_pending_bank_transfer_does_not_block_the_handover()
    {
        // B2B transfers are settled later (or monthly); only cash at the counter must be received first.
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed, method: PaymentMethod.BankTransfer));
        _h.Payments.GetUnconfirmedAmountAsync(default, default).ReturnsForAnyArgs(1200m);

        var result = await FacadeWithStubs().StartRentalAsync(booking.Id, new StartRentalRequest(1000, 100, null));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    [Fact]
    public async Task StartRental_releases_the_deposit_when_the_pickup_inspection_fails()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        var holdId = Guid.NewGuid();
        _h.Payments.PreAuthorizeDepositAsync(default!).ReturnsForAnyArgs(Result.Success(new DepositHold(holdId, 1000m, "MDL")));
        _h.Payments.ReleaseDepositAsync(default).ReturnsForAnyArgs(Result.Success());
        var inspections = Substitute.For<IInspectionService>();
        inspections.PerformPickupInspectionAsync(default, default, default!).ReturnsForAnyArgs(Result.Failure<InspectionReport>(Error.Failure("Inspection.Failed", "Tablet offline")));
        var facade = new RentalFacade(_h.Repository, _contracts, _h.Payments, inspections, _h.Policies, _h.CurrentUser, _h.Clock, Log<RentalFacade>());

        var result = await facade.StartRentalAsync(booking.Id, new StartRentalRequest(1000, 100, null));

        Assert.Equal("Inspection.Failed", result.Error.Code);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        await _h.Payments.Received(1).ReleaseDepositAsync(holdId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FinishRental_with_stubs_completes_a_clean_on_time_return_without_fees()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        _h.Clock.Now = booking.ReturnAt;

        var result = await FacadeWithStubs().FinishRentalAsync(booking.Id, new FinishRentalRequest(1500, 100, true, 0m, null));

        Assert.True(result.IsSuccess);
        Assert.Equal(BookingStatus.Completed, booking.Status);
        Assert.Empty(booking.Charges);
        Assert.True(Assert.Single(booking.DomainEvents.OfType<BookingRentalCompletedIntegrationEvent>()).ReturnInspectionPassed);
    }

    [Fact]
    public async Task FinishRental_computes_fees_takes_them_from_the_deposit_and_charges_the_rest()
    {
        // Picked up at 1000 km with 100% fuel; 3 days → 900 km included.
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        var holdId = booking.DepositHoldId!.Value;
        _h.Clock.Now = booking.ReturnAt.AddMinutes(90); // 1h30 late → 2 started hours
        var inspections = Substitute.For<IInspectionService>();
        inspections.PerformReturnInspectionAsync(default, default, default, default!).ReturnsForAnyArgs(c =>
            Result.Success(new InspectionReport(Guid.NewGuid(), c.ArgAt<VehicleCondition>(3), [new DamageFinding("Oglindă spartă", 500m)], HasSevereDamage: true)));
        _h.Payments.CaptureDepositAsync(default, default, default!).ReturnsForAnyArgs(Result.Success());
        _h.Payments.ReleaseDepositAsync(default).ReturnsForAnyArgs(Result.Success());
        var facade = new RentalFacade(_h.Repository, Substitute.For<IRentalContractService>(), _h.Payments, inspections, _h.Policies, _h.CurrentUser, _h.Clock, Log<RentalFacade>());

        var result = await facade.FinishRentalAsync(booking.Id, new FinishRentalRequest(Mileage: 2000, FuelLevelPercent: 80, IsClean: false, TrafficFines: 150m, null));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        var fees = booking.Charges.ToDictionary(c => c.Kind, c => c.Amount);
        Assert.Equal(200m, fees[BookingChargeKind.ExtraKm]);     // 100 km × 2.00
        Assert.Equal(300m, fees[BookingChargeKind.Fuel]);        // 20% × 15.00
        Assert.Equal(200m, fees[BookingChargeKind.LateReturn]);  // 2 h × 100.00
        Assert.Equal(250m, fees[BookingChargeKind.Cleaning]);
        Assert.Equal(500m, fees[BookingChargeKind.Damage]);
        Assert.Equal(150m, fees[BookingChargeKind.TrafficFine]);

        await _h.Payments.Received(1).CaptureDepositAsync(holdId, 1000m, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _h.Payments.Received(1).ChargeAsync(Arg.Is<ChargeRequest>(r => r.BookingId == booking.Id && r.Amount == 600m), Arg.Any<CancellationToken>());
        await _h.Payments.Received(1).ReleaseDepositAsync(holdId, Arg.Any<CancellationToken>());
        Assert.False(Assert.Single(booking.DomainEvents.OfType<BookingRentalCompletedIntegrationEvent>()).ReturnInspectionPassed);
    }

    [Fact]
    public async Task Lateness_counts_until_the_return_inspection_not_until_the_damage_cases_were_decided()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        var inspectedAt = booking.ReturnAt.AddMinutes(10);   // within the grace period
        _h.Clock.Now = booking.ReturnAt.AddHours(5);         // FinishRental after the mechanic and the operator
        _inspections.PerformReturnInspectionAsync(default, default, default, default!).ReturnsForAnyArgs(c =>
            Result.Success(new InspectionReport(Guid.NewGuid(), c.ArgAt<VehicleCondition>(3), [], CompletedAt: inspectedAt)));

        var result = await FacadeWithStubs().FinishRentalAsync(booking.Id, new FinishRentalRequest(1500, 100, true, 0m, null));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.DoesNotContain(booking.Charges, c => c.Kind == BookingChargeKind.LateReturn);
    }

    [Fact]
    public async Task A_minor_damage_covered_by_full_insurance_costs_nothing_and_the_car_stays_available()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        _h.Clock.Now = booking.ReturnAt;
        _inspections.PerformReturnInspectionAsync(default, default, default, default!).ReturnsForAnyArgs(c =>
            Result.Success(new InspectionReport(Guid.NewGuid(), c.ArgAt<VehicleCondition>(3), [new DamageFinding("Zgârietură ușă", 0m)], HasSevereDamage: false)));

        var result = await FacadeWithStubs().FinishRentalAsync(booking.Id, new FinishRentalRequest(1500, 100, true, 0m, null));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Empty(booking.Charges);
        Assert.True(Assert.Single(booking.DomainEvents.OfType<BookingRentalCompletedIntegrationEvent>()).ReturnInspectionPassed);
    }

    [Fact]
    public async Task FinishRental_waits_for_the_damage_cases()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        _inspections.PerformReturnInspectionAsync(default, default, default, default!).ReturnsForAnyArgs(
            Result.Failure<InspectionReport>(Error.Conflict("Inspections.DamageCasesPending", "1 damage case pending")));

        var result = await FacadeWithStubs().FinishRentalAsync(booking.Id, new FinishRentalRequest(1500, 100, true, 0m, null));

        Assert.Equal("Inspections.DamageCasesPending", result.Error.Code);
        Assert.Equal(BookingStatus.Active, booking.Status);
        await _h.Payments.DidNotReceiveWithAnyArgs().CaptureDepositAsync(default, default, default!);
    }

    [Fact]
    public async Task Unlimited_km_extra_removes_the_extra_km_fee()
    {
        var draft = Modules.Bookings.Domain.Booking.CreateDraft(CustomerId, PartnerId, Guid.NewGuid(), VehicleClass.Compact, LocationId, LocationId,
            Now.AddDays(3), Now.AddDays(4), [new BookingExtra(ExtraType.UnlimitedKm, 1)], null);
        draft.ApplyQuote("MDL", 400m, 1000m, []);
        draft.Hold(Now, 15, 120);
        draft.MarkPaid(Guid.NewGuid(), 400m, PaymentMethod.Card, Now);
        draft.Confirm(OperatorId, Now);
        draft.Start(new RentalContractInfo(Guid.NewGuid(), "C"), Guid.NewGuid(), Report(1000, 100), draft.PickupAt);

        var fees = ReturnFeeCalculator.Calculate(draft, BookingPolicy.CreateDefault(PartnerId), Report(5000, 100), 0m, draft.ReturnAt);

        Assert.Empty(fees);
    }
}
