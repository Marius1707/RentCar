using NSubstitute;
using RentCar.Modules.Pricing.Application;
using RentCar.Shared.Results;

namespace RentCar.Tests.Pricing;

public sealed class TenantPricingAdminServiceProxyTests
{
    private static readonly Guid CompanyA = Guid.NewGuid();
    private static readonly Guid CompanyB = Guid.NewGuid();

    private readonly IPricingAdminService _inner = Substitute.For<IPricingAdminService>();

    public TenantPricingAdminServiceProxyTests()
    {
        _inner.ListTariffsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success<IReadOnlyList<TariffDto>>([]));
        _inner.DeletePromoCodeAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());
    }

    [Fact]
    public async Task Operator_manages_pricing_of_own_company()
    {
        var proxy = new TenantPricingAdminServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        Assert.True((await proxy.ListTariffsAsync(CompanyA)).IsSuccess);
        Assert.True((await proxy.DeletePromoCodeAsync(CompanyA, Guid.NewGuid())).IsSuccess);
    }

    [Fact]
    public async Task Operator_cannot_touch_another_company_and_the_call_is_not_forwarded()
    {
        var proxy = new TenantPricingAdminServiceProxy(_inner, TestCurrentUser.Operator(CompanyA));

        Assert.Equal(ErrorType.NotFound, (await proxy.ListTariffsAsync(CompanyB)).Error.Type);
        Assert.Equal(ErrorType.NotFound, (await proxy.DeletePromoCodeAsync(CompanyB, Guid.NewGuid())).Error.Type);
        Assert.Empty(_inner.ReceivedCalls());
    }

    [Fact]
    public async Task Mechanic_of_the_company_is_forbidden()
    {
        var proxy = new TenantPricingAdminServiceProxy(_inner, TestCurrentUser.Mechanic(CompanyA));

        Assert.Equal(ErrorType.Forbidden, (await proxy.ListTariffsAsync(CompanyA)).Error.Type);
        Assert.Empty(_inner.ReceivedCalls());
    }

    [Fact]
    public async Task Admin_manages_every_company()
    {
        var proxy = new TenantPricingAdminServiceProxy(_inner, TestCurrentUser.Admin());

        Assert.True((await proxy.ListTariffsAsync(CompanyA)).IsSuccess);
        Assert.True((await proxy.ListTariffsAsync(CompanyB)).IsSuccess);
    }
}
