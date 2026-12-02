using NSubstitute;
using RentCar.Modules.Partners.Application;
using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Shared.Results;

namespace RentCar.Tests.Partners;

public sealed class TenantPartnerServiceProxyTests
{
    private static readonly Guid CompanyA = Guid.NewGuid();
    private static readonly Guid CompanyB = Guid.NewGuid();

    private readonly IPartnerService _inner = Substitute.For<IPartnerService>();

    public TenantPartnerServiceProxyTests()
    {
        _inner.GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Result.Success(Partner(call.Arg<Guid>())));
        _inner.ListAsync(Arg.Any<PartnerListQuery>(), Arg.Any<CancellationToken>())
            .Returns(call => Result.Success(new PagedResult<PartnerListItemDto>([], 1, 20, 0)));
        _inner.AddLocationAsync(Arg.Any<Guid>(), Arg.Any<LocationRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Result.Success(LocationDto(call.Arg<Guid>())));
        _inner.CreateAsync(Arg.Any<CreatePartnerRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success(Partner(CompanyA)));
    }

    [Fact]
    public async Task Operator_sees_own_company()
    {
        var proxy = new TenantPartnerServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        var result = await proxy.GetAsync(CompanyA);

        Assert.True(result.IsSuccess);
        await _inner.Received(1).GetAsync(CompanyA, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Operator_cannot_see_another_company_and_the_call_never_reaches_the_service()
    {
        var proxy = new TenantPartnerServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        var result = await proxy.GetAsync(CompanyB);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.NotFound, result.Error.Type); // existence is not revealed
        await _inner.DidNotReceive().GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Operator_cannot_read_structure_or_locations_of_another_company()
    {
        var proxy = new TenantPartnerServiceProxy(_inner, TestCurrentUser.Mechanic(CompanyA));

        Assert.Equal(ErrorType.NotFound, (await proxy.GetStructureAsync(CompanyB)).Error.Type);
        Assert.Equal(ErrorType.NotFound, (await proxy.ListLocationsAsync(CompanyB)).Error.Type);
        Assert.Equal(ErrorType.NotFound, (await proxy.GetLocationAsync(CompanyB, Guid.NewGuid())).Error.Type);
        Assert.Empty(_inner.ReceivedCalls());
    }

    [Fact]
    public async Task Operator_list_is_always_restricted_to_own_company_whatever_filter_is_sent()
    {
        var proxy = new TenantPartnerServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        await proxy.ListAsync(new PartnerListQuery { PartnerId = CompanyB, Text = "x" });

        await _inner.Received(1).ListAsync(
            Arg.Is<PartnerListQuery>(q => q.PartnerId == CompanyA && q.Text == "x"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Admin_sees_every_company_and_list_is_not_filtered()
    {
        var proxy = new TenantPartnerServiceProxy(_inner, TestCurrentUser.Admin());

        Assert.True((await proxy.GetAsync(CompanyA)).IsSuccess);
        Assert.True((await proxy.GetAsync(CompanyB)).IsSuccess);

        var query = new PartnerListQuery();
        await proxy.ListAsync(query);
        await _inner.Received(1).ListAsync(Arg.Is<PartnerListQuery>(q => q.PartnerId == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Only_admin_can_create_companies()
    {
        var request = new CreatePartnerRequest("X", "1234567890123", "a@b.md", "+37360000000", null, null);

        var asOperator = await new TenantPartnerServiceProxy(_inner, TestCurrentUser.Operator(CompanyA)).CreateAsync(request);
        Assert.Equal(ErrorType.Forbidden, asOperator.Error.Type);
        await _inner.DidNotReceive().CreateAsync(Arg.Any<CreatePartnerRequest>(), Arg.Any<CancellationToken>());

        var asAdmin = await new TenantPartnerServiceProxy(_inner, TestCurrentUser.Admin()).CreateAsync(request);
        Assert.True(asAdmin.IsSuccess);
    }

    [Fact]
    public async Task Operator_manages_locations_of_own_company_only()
    {
        var proxy = new TenantPartnerServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        Assert.True((await proxy.AddLocationAsync(CompanyA, LocationRequest())).IsSuccess);
        Assert.Equal(ErrorType.NotFound, (await proxy.AddLocationAsync(CompanyB, LocationRequest())).Error.Type);
        Assert.Equal(ErrorType.NotFound, (await proxy.RemoveLocationAsync(CompanyB, Guid.NewGuid())).Error.Type);

        await _inner.Received(1).AddLocationAsync(CompanyA, Arg.Any<LocationRequest>(), Arg.Any<CancellationToken>());
        await _inner.DidNotReceive().AddLocationAsync(CompanyB, Arg.Any<LocationRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Mechanic_reads_own_company_but_cannot_change_locations()
    {
        var proxy = new TenantPartnerServiceProxy(_inner, TestCurrentUser.Mechanic(CompanyA));

        Assert.True((await proxy.GetAsync(CompanyA)).IsSuccess);
        Assert.Equal(ErrorType.Forbidden, (await proxy.AddLocationAsync(CompanyA, LocationRequest())).Error.Type);
    }

    [Fact]
    public async Task Client_and_anonymous_see_nothing()
    {
        foreach (var user in new[] { TestCurrentUser.Client(), TestCurrentUser.Anonymous() })
        {
            var proxy = new TenantPartnerServiceProxy(_inner, user);

            Assert.Equal(ErrorType.NotFound, (await proxy.GetAsync(CompanyA)).Error.Type);
            Assert.Equal(0, (await proxy.ListAsync(new PartnerListQuery())).Value.TotalCount);
        }

        Assert.Empty(_inner.ReceivedCalls());
    }

    private static PartnerDto Partner(Guid id) =>
        new(id, "Company", "1234567890123", "a@b.md", "+37360000000", null, null, PartnerStatus.Active, null, [], DateTime.UtcNow, null);

    private static LocationDto LocationDto(Guid partnerId) =>
        new(Guid.NewGuid(), partnerId, "Loc", "Addr", "City", "MD", null, null, null, true, []);

    private static LocationRequest LocationRequest() => new("Loc", "Addr", "City", "MD", null, null, null, null);
}
