using NSubstitute;
using RentCar.Modules.Bookings.Application.Validation;
using RentCar.Modules.Bookings.Domain;
using static RentCar.Tests.Booking.BookingTestHarness;

namespace RentCar.Tests.Booking;

public sealed class BookingValidationChainTests
{
    private readonly BookingTestHarness _h = new();
    private readonly Guid _vehicleId = Guid.NewGuid();

    private BookingValidationContext Context(CustomerInfo? customer = null, VehicleClass vehicleClass = VehicleClass.Compact, bool operational = true, DateTime? pickup = null, int days = 3) =>
        new(customer ?? Customer(), Vehicle(_vehicleId, vehicleClass, operational), pickup ?? Now.AddDays(3), (pickup ?? Now.AddDays(3)).AddDays(days),
            BookingPolicy.CreateDefault(PartnerId), 1000m, "MDL");

    private IBookingValidator FullChain() => BookingValidationChain.Link(
        new VehicleAvailabilityHandler(_h.Availability),
        new VehicleDocumentsHandler(_h.Fleet, _h.LocalClock),
        new DriverEligibilityHandler(_h.LocalClock),
        new BlacklistHandler(),
        new CustomerDocumentsApprovedHandler(),
        new DepositCoverageHandler(_h.Payments));

    // ---- 1. Availability (+ 2 h buffer) ----

    [Fact]
    public async Task Overlapping_booking_of_the_same_vehicle_is_rejected()
    {
        _h.Store(_h.BookingIn(BookingStatus.Confirmed, _vehicleId, Now.AddDays(3)));

        var result = await new VehicleAvailabilityHandler(_h.Availability).ValidateAsync(Context(pickup: Now.AddDays(4)));

        Assert.Equal("Booking.VehicleNotAvailable", result.Error.Code);
    }

    [Theory]
    [InlineData(60, false)]   // starts 1 h after the other's return → inside the 2 h buffer
    [InlineData(119, false)]
    [InlineData(120, true)]   // exactly at return + buffer → free
    [InlineData(300, true)]
    public async Task Preparation_buffer_of_two_hours_is_respected(int minutesAfterReturn, bool free)
    {
        var existing = _h.Store(_h.BookingIn(BookingStatus.Confirmed, _vehicleId, Now.AddDays(3)));

        var result = await new VehicleAvailabilityHandler(_h.Availability).ValidateAsync(Context(pickup: existing.ReturnAt.AddMinutes(minutesAfterReturn), days: 1));

        Assert.Equal(free, result.IsSuccess);
    }

    [Fact]
    public async Task A_booking_ending_less_than_two_hours_before_another_starts_is_rejected()
    {
        var existing = _h.Store(_h.BookingIn(BookingStatus.Confirmed, _vehicleId, Now.AddDays(5)));

        // ends 1 h before the existing pickup → its own buffer overlaps
        var result = await new VehicleAvailabilityHandler(_h.Availability).ValidateAsync(Context(pickup: existing.PickupAt.AddDays(-1).AddHours(-1), days: 1));

        Assert.True(result.IsFailure);
    }

    [Theory]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Expired)]
    [InlineData(BookingStatus.Rejected)]
    [InlineData(BookingStatus.Completed)]
    public async Task Closed_bookings_do_not_block_the_vehicle(BookingStatus status)
    {
        _h.Store(_h.BookingIn(status, _vehicleId, Now.AddDays(3)));

        Assert.True((await new VehicleAvailabilityHandler(_h.Availability).ValidateAsync(Context())).IsSuccess);
    }

    [Fact]
    public async Task Vehicle_in_service_or_damaged_is_rejected()
    {
        var result = await new VehicleAvailabilityHandler(_h.Availability).ValidateAsync(Context(operational: false));

        Assert.Equal("Booking.VehicleNotOperational", result.Error.Code);
    }

    // ---- 2. RCA / ITP ----

    [Fact]
    public async Task Vehicle_without_valid_rca_or_itp_for_the_whole_rental_is_rejected()
    {
        _h.Fleet.GetInvalidMandatoryDocumentsAsync(_vehicleId, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["ITP"]));

        var result = await new VehicleDocumentsHandler(_h.Fleet, _h.LocalClock).ValidateAsync(Context());

        Assert.Equal("Booking.VehicleDocumentsInvalid", result.Error.Code);
        Assert.Contains("ITP", result.Error.Message);
    }

    // ---- 3. Age and licence ----

    [Theory]
    [InlineData(VehicleClass.Compact, 21, 2, true)]
    [InlineData(VehicleClass.Compact, 20, 2, false)]
    [InlineData(VehicleClass.Compact, 30, 1, false)]
    [InlineData(VehicleClass.Premium, 25, 3, true)]
    [InlineData(VehicleClass.Premium, 24, 5, false)]
    [InlineData(VehicleClass.Premium, 30, 2, false)]
    [InlineData(VehicleClass.Van, 21, 2, true)]
    public async Task Driver_age_and_licence_seniority_depend_on_the_class(VehicleClass vehicleClass, int age, int licenseYears, bool expected)
    {
        var result = await new DriverEligibilityHandler(_h.LocalClock).ValidateAsync(Context(Customer(age, licenseYears), vehicleClass));

        Assert.Equal(expected, result.IsSuccess);
    }

    [Fact]
    public async Task Age_is_computed_on_the_pickup_date()
    {
        var pickup = Now.AddDays(3);
        var turns21DayAfterPickup = Customer(21, 5, on: pickup.AddDays(1));

        Assert.Equal("Booking.DriverTooYoung", (await new DriverEligibilityHandler(_h.LocalClock).ValidateAsync(Context(turns21DayAfterPickup, pickup: pickup))).Error.Code);
    }

    [Fact]
    public async Task Licence_without_category_b_is_rejected()
    {
        Assert.Equal("Booking.LicenseCategoryMissing", (await new DriverEligibilityHandler(_h.LocalClock).ValidateAsync(Context(Customer(category: "A,C")))).Error.Code);
        Assert.True((await new DriverEligibilityHandler(_h.LocalClock).ValidateAsync(Context(Customer(category: "A,BE")))).IsSuccess);
    }

    // ---- 4–6 ----

    [Fact]
    public async Task Blacklisted_client_is_rejected()
    {
        Assert.Equal("Booking.CustomerBlacklisted", (await new BlacklistHandler().ValidateAsync(Context(Customer(blacklisted: true)))).Error.Code);
    }

    [Theory]
    [InlineData(CustomerVerificationStatus.Pending)]
    [InlineData(CustomerVerificationStatus.Rejected)]
    public async Task Documents_not_approved_are_rejected(CustomerVerificationStatus status)
    {
        Assert.Equal("Booking.DocumentsNotApproved", (await new CustomerDocumentsApprovedHandler().ValidateAsync(Context(Customer(status: status)))).Error.Code);
    }

    [Fact]
    public async Task Deposit_that_cannot_be_pre_authorised_is_rejected()
    {
        _h.Payments.CanCoverDepositAsync(CustomerId, 1000m, "MDL", Arg.Any<CancellationToken>()).Returns(false);

        Assert.Equal("Booking.DepositNotCoverable", (await new DepositCoverageHandler(_h.Payments).ValidateAsync(Context())).Error.Code);
    }

    // ---- The chain ----

    [Fact]
    public async Task Valid_request_passes_the_whole_chain()
    {
        Assert.True((await FullChain().ValidateAsync(Context())).IsSuccess);
    }

    [Fact]
    public async Task Chain_stops_at_the_first_failing_handler_in_order()
    {
        // Both the age and the blacklist rule fail; age comes first in the chain.
        var result = await FullChain().ValidateAsync(Context(Customer(age: 19, blacklisted: true)));

        Assert.Equal("Booking.DriverTooYoung", result.Error.Code);
        await _h.Payments.DidNotReceiveWithAnyArgs().CanCoverDepositAsync(default, default, default!);
    }

    [Fact]
    public async Task Order_comes_from_how_the_chain_is_linked()
    {
        var reversed = BookingValidationChain.Link(new BlacklistHandler(), new DriverEligibilityHandler(_h.LocalClock));

        Assert.Equal("Booking.CustomerBlacklisted", (await reversed.ValidateAsync(Context(Customer(age: 19, blacklisted: true)))).Error.Code);
    }
}
