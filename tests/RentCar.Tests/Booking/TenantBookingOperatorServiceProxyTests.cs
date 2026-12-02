using NSubstitute;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Results;

namespace RentCar.Tests.Booking;

public sealed class TenantBookingOperatorServiceProxyTests
{
    private static readonly Guid CompanyA = Guid.NewGuid();
    private static readonly Guid CompanyB = Guid.NewGuid();
    private static readonly Guid BookingOfB = Guid.NewGuid();

    private readonly IBookingOperatorService _inner = Substitute.For<IBookingOperatorService>();

    public TenantBookingOperatorServiceProxyTests()
    {
        _inner.GetAsync(BookingOfB, Arg.Any<CancellationToken>()).Returns(Result.Success(Dto(BookingOfB, CompanyB)));
        _inner.ListAsync(Arg.Any<OperatorBookingQuery>(), Arg.Any<CancellationToken>()).Returns(Result.Success(new PagedResult<OperatorBookingListItemDto>([], 1, 20, 0)));
        _inner.ConfirmAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Result.Success(Dto(BookingOfB, CompanyB)));
    }

    [Fact]
    public async Task Operator_cannot_act_on_another_company_booking()
    {
        var proxy = new TenantBookingOperatorServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        Assert.Equal(ErrorType.NotFound, (await proxy.ConfirmAsync(BookingOfB)).Error.Type);
        await _inner.DidNotReceive().ConfirmAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Operator_list_is_forced_to_its_company()
    {
        var proxy = new TenantBookingOperatorServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        await proxy.ListAsync(new OperatorBookingQuery { PartnerId = CompanyB });

        await _inner.Received(1).ListAsync(Arg.Is<OperatorBookingQuery>(q => q.PartnerId == CompanyA), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Admin_acts_on_any_booking_and_clients_are_forbidden()
    {
        Assert.True((await new TenantBookingOperatorServiceProxy(_inner, TestCurrentUser.Admin()).ConfirmAsync(BookingOfB)).IsSuccess);
        Assert.Equal(ErrorType.Forbidden, (await new TenantBookingOperatorServiceProxy(_inner, TestCurrentUser.Client()).ConfirmAsync(BookingOfB)).Error.Type);
    }

    private static BookingDto Dto(Guid id, Guid partnerId) => new(
        id, BookingStatus.PendingConfirmation, Guid.NewGuid(), partnerId, Guid.NewGuid(), VehicleClass.Compact, Guid.NewGuid(), Guid.NewGuid(),
        DateTime.UtcNow, DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1), null, [], null, "MDL", 400m, 1000m, [], 400m, 0m, [],
        null, null, null, null, null, null, null, DateTime.UtcNow);
}
