using NSubstitute;
using RentCar.Modules.Fleet.Application.Vehicles;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Shared.Results;

namespace RentCar.Tests.Fleet;

public sealed class TenantVehicleServiceProxyTests
{
    private static readonly Guid CompanyA = Guid.NewGuid();
    private static readonly Guid CompanyB = Guid.NewGuid();
    private static readonly Guid VehicleOfA = Guid.NewGuid();
    private static readonly Guid VehicleOfB = Guid.NewGuid();

    private readonly IVehicleService _inner = Substitute.For<IVehicleService>();

    public TenantVehicleServiceProxyTests()
    {
        _inner.GetAsync(VehicleOfA, Arg.Any<CancellationToken>()).Returns(Result.Success(Vehicle(VehicleOfA, CompanyA)));
        _inner.GetAsync(VehicleOfB, Arg.Any<CancellationToken>()).Returns(Result.Success(Vehicle(VehicleOfB, CompanyB)));
        _inner.SearchAsync(Arg.Any<VehicleSearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success(new PagedResult<VehicleListItemDto>([], 1, 20, 0)));
        _inner.ChangeStatusAsync(Arg.Any<Guid>(), Arg.Any<ChangeVehicleStatusRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Result.Success(Vehicle(call.Arg<Guid>(), CompanyA)));
        _inner.RegisterAsync(Arg.Any<RegisterVehicleRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Result.Success(Vehicle(Guid.NewGuid(), call.Arg<RegisterVehicleRequest>().PartnerId)));
    }

    [Fact]
    public async Task Operator_sees_only_vehicles_of_own_company()
    {
        var proxy = new TenantVehicleServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        Assert.True((await proxy.GetAsync(VehicleOfA)).IsSuccess);

        var foreign = await proxy.GetAsync(VehicleOfB);
        Assert.True(foreign.IsFailure);
        Assert.Equal("Fleet.Vehicle.NotFound", foreign.Error.Code);
    }

    [Fact]
    public async Task Operator_search_is_forced_to_own_company()
    {
        var proxy = new TenantVehicleServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        await proxy.SearchAsync(new VehicleSearchQuery { PartnerId = CompanyB, Class = VehicleClass.Suv });

        await _inner.Received(1).SearchAsync(
            Arg.Is<VehicleSearchQuery>(q => q.PartnerId == CompanyA && q.Class == VehicleClass.Suv),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Operator_cannot_change_status_of_another_company_vehicle()
    {
        var proxy = new TenantVehicleServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        var result = await proxy.ChangeStatusAsync(VehicleOfB, new ChangeVehicleStatusRequest(VehicleTransition.Reserve, null));

        Assert.Equal(ErrorType.NotFound, result.Error.Type);
        await _inner.DidNotReceive().ChangeStatusAsync(Arg.Any<Guid>(), Arg.Any<ChangeVehicleStatusRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Operator_cannot_register_a_vehicle_for_another_company()
    {
        var proxy = new TenantVehicleServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        Assert.Equal(ErrorType.Forbidden, (await proxy.RegisterAsync(RegisterRequest(CompanyB))).Error.Type);
        Assert.True((await proxy.RegisterAsync(RegisterRequest(CompanyA))).IsSuccess);
    }

    [Fact]
    public async Task Mechanic_can_change_status_but_not_edit_own_company_vehicles()
    {
        var proxy = new TenantVehicleServiceProxy(_inner, TestCurrentUser.Mechanic(CompanyA));

        Assert.True((await proxy.ChangeStatusAsync(VehicleOfA, new ChangeVehicleStatusRequest(VehicleTransition.SendToService, null))).IsSuccess);
        Assert.Equal(ErrorType.Forbidden, (await proxy.DeleteAsync(VehicleOfA)).Error.Type);
        await _inner.DidNotReceive().DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Admin_sees_and_manages_every_company()
    {
        var proxy = new TenantVehicleServiceProxy(_inner, TestCurrentUser.Admin());

        Assert.True((await proxy.GetAsync(VehicleOfA)).IsSuccess);
        Assert.True((await proxy.GetAsync(VehicleOfB)).IsSuccess);
        Assert.True((await proxy.ChangeStatusAsync(VehicleOfB, new ChangeVehicleStatusRequest(VehicleTransition.Reserve, null))).IsSuccess);
        Assert.True((await proxy.RegisterAsync(RegisterRequest(CompanyB))).IsSuccess);

        await proxy.SearchAsync(new VehicleSearchQuery());
        await _inner.Received(1).SearchAsync(Arg.Is<VehicleSearchQuery>(q => q.PartnerId == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Client_gets_an_empty_search()
    {
        var proxy = new TenantVehicleServiceProxy(_inner, TestCurrentUser.Client());

        var result = await proxy.SearchAsync(new VehicleSearchQuery());

        Assert.Equal(0, result.Value.TotalCount);
        await _inner.DidNotReceive().SearchAsync(Arg.Any<VehicleSearchQuery>(), Arg.Any<CancellationToken>());
    }

    private static VehicleDto Vehicle(Guid id, Guid partnerId) => new(
        id, partnerId, Guid.NewGuid(), "WVWZZZ1KZBW000001", "ABC123", "VW", "Golf", 2023, 1000,
        FuelType.Petrol, Transmission.Manual, 5, VehicleClass.Compact, "White", [], [],
        VehicleStatus.Available, [], DateTime.UtcNow, null);

    private static RegisterVehicleRequest RegisterRequest(Guid partnerId) => new(
        partnerId, Guid.NewGuid(), "WVWZZZ1KZBW000002", "XYZ 999", "VW", "Polo", 2024, 0,
        FuelType.Petrol, Transmission.Manual, 5, VehicleClass.Economy, "Red", null, null);
}
