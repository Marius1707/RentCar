using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Application.Validation;
using RentCar.Modules.Bookings.Domain;
using RentCar.Modules.Inspections.Application;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using static RentCar.Tests.Booking.BookingTestHarness;

namespace RentCar.Tests.Booking;

/// <summary>Backend additions for the client portal: cancellation preview, client extension, the client's inspections.</summary>
public sealed class ClientPortalBackendTests
{
    private readonly BookingTestHarness _h = new();

    private ClientBookingService Service(Guid? customerId = null) => new(
        _h.Repository, _h.Availability, _h.Policies, Substitute.For<IBookingValidator>(), _h.Invoker, _h.Factory,
        _h.Fleet, Substitute.For<IPartnerDirectory>(), _h.Customers, _h.Pricing, _h.Payments,
        new TestCurrentUser(UserRole.Client, null, customerId ?? CustomerId), _h.Clock,
        new AvailabilityQueryValidator(_h.Clock), new CreateBookingRequestValidator(_h.Clock), new RebookRequestValidator(_h.Clock), new ReasonRequestValidator(),
        new ExtendBookingRequestValidator(), NullLogger<ClientBookingService>.Instance);

    [Fact]
    public async Task Cancellation_preview_shows_the_policy_penalty_without_changing_the_booking()
    {
        // Paid, pickup in 30 h → default policy: 50 % between 48 h and 24 h.
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed, pickupAt: Now.AddHours(30)));
        var paid = booking.NetPaid;

        var preview = await Service().PreviewCancellationAsync(booking.Id);

        Assert.True(preview.IsSuccess);
        Assert.True(preview.Value.CanCancel);
        Assert.Equal(paid, preview.Value.Paid);
        Assert.Equal(50m, preview.Value.PenaltyPercent);
        Assert.Equal(paid / 2, preview.Value.Penalty);
        Assert.Equal(paid - preview.Value.Penalty, preview.Value.Refund);
        Assert.Equal(30, preview.Value.HoursBeforePickup);
        Assert.NotEmpty(preview.Value.Tiers);
        Assert.Equal(BookingStatus.Confirmed, booking.Status); // nothing changed
        await _h.Payments.DidNotReceiveWithAnyArgs().RefundAsync(default, default, default!, default!);
    }

    [Fact]
    public async Task Cancellation_preview_is_free_more_than_48_hours_before_pickup()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Confirmed, pickupAt: Now.AddDays(5)));

        var preview = await Service().PreviewCancellationAsync(booking.Id);

        Assert.Equal(0m, preview.Value.Penalty);
        Assert.Equal(booking.NetPaid, preview.Value.Refund);
    }

    [Fact]
    public async Task Another_clients_booking_is_not_found_for_preview_and_extension()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        var stranger = Service(Guid.NewGuid());

        Assert.Equal(ErrorType.NotFound, (await stranger.PreviewCancellationAsync(booking.Id)).Error.Type);
        Assert.Equal(ErrorType.NotFound, (await stranger.ExtendAsync(booking.Id, new ExtendBookingRequest(booking.ReturnAt.AddDays(1)))).Error.Type);
    }

    [Fact]
    public async Task The_client_extends_its_active_rental_through_the_extend_command()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        var newReturn = booking.ReturnAt.AddDays(1);

        var result = await Service().ExtendAsync(booking.Id, new ExtendBookingRequest(newReturn));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal(newReturn, result.Value.ReturnAt);
        Assert.Contains(_h.Repository.Audit, a => a.BookingId == booking.Id && a.Action == "ExtendBooking");
    }

    [Fact]
    public async Task Extending_to_an_earlier_time_is_a_validation_or_domain_error()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));

        var result = await Service().ExtendAsync(booking.Id, new ExtendBookingRequest(booking.ReturnAt.AddHours(-1)));

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task A_client_lists_only_the_inspections_of_its_own_rentals()
    {
        var clientId = Guid.NewGuid();
        var inner = Substitute.For<IInspectionApi>();
        inner.ListAsync(default!).ReturnsForAnyArgs(Result.Success<IReadOnlyList<InspectionDto>>([]));
        var proxy = new TenantInspectionApiProxy(inner, new TestCurrentUser(UserRole.Client, null, clientId));

        var result = await proxy.ListAsync(new InspectionFilter(PartnerId: Guid.NewGuid(), BookingId: Guid.NewGuid()));

        Assert.True(result.IsSuccess);
        await inner.Received(1).ListAsync(Arg.Is<InspectionFilter>(f => f.CustomerId == clientId && f.PartnerId == null && f.BookingId != null), Arg.Any<CancellationToken>());
    }
}
