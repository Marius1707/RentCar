using NSubstitute;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Application.Validation;
using RentCar.Modules.Bookings.Domain;
using static RentCar.Tests.Booking.BookingTestHarness;

namespace RentCar.Tests.Booking;

/// <summary>Booking validations use the local (Chisinau) date; Booking raises the events Contracts listens to.</summary>
public sealed class BookingLocalTimeAndContractEventsTests
{
    // Thu 9 July 2026, 22:30 UTC = Fri 10 July, 01:30 in Chisinau (UTC+3).
    private static readonly DateTime LateEveningUtc = new(2026, 7, 9, 22, 30, 0, DateTimeKind.Utc);

    private readonly BookingTestHarness _h = new();

    private BookingValidationContext Context(CustomerInfo customer, DateTime pickup) =>
        new(customer, Vehicle(Guid.NewGuid()), pickup, pickup.AddDays(2), BookingPolicy.CreateDefault(PartnerId), 1000m, "MDL");

    private static CustomerInfo BornOn(DateOnly dateOfBirth) =>
        new(CustomerId, "ion@example.md", "Ion Popescu", dateOfBirth, new DateOnly(2023, 1, 1), "B", CustomerVerificationStatus.Approved, false, null);

    [Fact]
    public async Task Driver_whose_birthday_is_already_today_in_chisinau_is_old_enough()
    {
        // 21 on 10 July 2026 — local pickup date; the UTC date (9 July) would make him 20.
        var customer = BornOn(new DateOnly(2005, 7, 10));

        var result = await new DriverEligibilityHandler(_h.LocalClock).ValidateAsync(Context(customer, LateEveningUtc));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    [Fact]
    public async Task Driver_turning_21_the_next_local_day_is_still_too_young()
    {
        var customer = BornOn(new DateOnly(2005, 7, 11));

        var result = await new DriverEligibilityHandler(_h.LocalClock).ValidateAsync(Context(customer, LateEveningUtc));

        Assert.Equal("Booking.DriverTooYoung", result.Error.Code);
    }

    [Fact]
    public async Task Vehicle_documents_are_checked_on_the_local_rental_days()
    {
        var context = Context(Customer(), LateEveningUtc);

        await new VehicleDocumentsHandler(_h.Fleet, _h.LocalClock).ValidateAsync(context);

        await _h.Fleet.Received(1).GetInvalidMandatoryDocumentsAsync(
            context.Vehicle.VehicleId, new DateOnly(2026, 7, 10), new DateOnly(2026, 7, 12), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Availability_search_asks_fleet_for_documents_valid_on_the_local_days()
    {
        await _h.Availability.FindFreeVehiclesAsync(new FleetVehicleSearch { LocationId = LocationId }, LateEveningUtc, LateEveningUtc.AddDays(1));

        await _h.Fleet.Received(1).SearchVehiclesAsync(
            Arg.Is<FleetVehicleSearch>(s => s.DocumentsValidFrom == new DateOnly(2026, 7, 10) && s.DocumentsValidTo == new DateOnly(2026, 7, 11)),
            Arg.Any<CancellationToken>());
    }

    // ---- Events for Contracts ----

    [Fact]
    public void Confirmation_publishes_the_data_of_the_contract()
    {
        var booking = _h.BookingIn(BookingStatus.PendingConfirmation);

        Assert.True(booking.Confirm(OperatorId, Now).IsSuccess);

        var e = Assert.Single(booking.DomainEvents.OfType<BookingConfirmedIntegrationEvent>());
        Assert.Equal((booking.Id, PartnerId, CustomerId, booking.VehicleId), (e.BookingId, e.PartnerId, e.CustomerId, e.VehicleId));
        Assert.Equal((booking.PickupAt, booking.ReturnAt, 1200m, 1000m), (e.PickupAt, e.ReturnAt, e.Total, e.Deposit));
        Assert.Equal("Base", Assert.Single(e.PriceLines).Kind);
    }

    [Fact]
    public void Cancelling_a_confirmed_booking_withdraws_it_for_contracts()
    {
        var booking = _h.BookingIn(BookingStatus.Confirmed);

        Assert.True(booking.Cancel("Client request", 0m, 0m, Now).IsSuccess);

        Assert.StartsWith("Cancelled", Assert.Single(booking.DomainEvents.OfType<BookingWithdrawnIntegrationEvent>()).Reason);
    }

    [Fact]
    public void Undoing_a_confirmation_withdraws_it_too()
    {
        var booking = _h.BookingIn(BookingStatus.Confirmed);

        Assert.True(booking.RevertConfirmation(Now).IsSuccess);

        Assert.Single(booking.DomainEvents.OfType<BookingWithdrawnIntegrationEvent>());
    }

    [Fact]
    public void Extension_and_its_undo_publish_the_return_change()
    {
        var booking = _h.BookingIn(BookingStatus.Active);
        var previous = booking.ReturnAt;

        Assert.True(booking.Extend(previous.AddDays(1), 400m, [new BookingPriceLine("Base", "Prelungire", 400m)], 400m, Now).IsSuccess);
        Assert.True(booking.RevertExtension(previous, 400m, 1, 400m, Now).IsSuccess);

        var events = booking.DomainEvents.OfType<BookingExtendedIntegrationEvent>().ToList();
        Assert.Equal(2, events.Count);
        Assert.Equal((previous, previous.AddDays(1), 400m, 1600m, false), (events[0].PreviousReturnAt, events[0].NewReturnAt, events[0].PriceChange, events[0].NewTotal, events[0].IsReverted));
        Assert.Equal((previous.AddDays(1), previous, -400m, 1200m, true), (events[1].PreviousReturnAt, events[1].NewReturnAt, events[1].PriceChange, events[1].NewTotal, events[1].IsReverted));
    }

    [Fact]
    public void Reassignment_publishes_the_vehicle_change()
    {
        var booking = _h.BookingIn(BookingStatus.Confirmed);
        var previous = booking.VehicleId;
        var next = Guid.NewGuid();

        Assert.True(booking.ReassignVehicle(next, Now).IsSuccess);

        var e = Assert.Single(booking.DomainEvents.OfType<BookingVehicleChangedIntegrationEvent>());
        Assert.Equal((previous, next), (e.PreviousVehicleId, e.NewVehicleId));
    }
}
