using Microsoft.Extensions.Options;
using RentCar.Modules.Payments.Application;
using RentCar.Modules.Payments.Application.Methods;
using RentCar.Modules.Payments.Domain;
using RentCar.Modules.Payments.Infrastructure.Gateways;
using RentCar.Modules.Payments.Infrastructure.Gateways.Stripe;
using RentCar.Shared.Auth;
using NSubstitute;
using RentCar.Shared.Time;

namespace RentCar.Tests.Payments;

public sealed class DepositLifecycleTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);

    private static Deposit NewDeposit(decimal amount = 1000m) =>
        Deposit.Hold(new DepositRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), amount, "MDL", PaymentMethod.Cash), "CASH-DEP-1", null, Guid.NewGuid(), Now);

    [Fact]
    public void Held_then_partially_captured_then_released()
    {
        var deposit = NewDeposit();
        Assert.Equal(DepositStatus.Held, deposit.Status);

        Assert.True(deposit.Capture(300m).IsSuccess);
        Assert.Equal(DepositStatus.PartiallyCaptured, deposit.Status);
        Assert.Equal(700m, deposit.Remaining);

        Assert.True(deposit.Capture(200m).IsSuccess);
        Assert.Equal(500m, deposit.CapturedAmount);

        Assert.True(deposit.Release(Now).IsSuccess);
        Assert.Equal(DepositStatus.Released, deposit.Status);
        Assert.Equal(Now, deposit.ReleasedAt);
    }

    [Fact]
    public void Capturing_everything_marks_it_captured()
    {
        var deposit = NewDeposit();

        deposit.Capture(1000m);

        Assert.Equal(DepositStatus.Captured, deposit.Status);
        Assert.Equal("Payments.Deposit.Closed", deposit.Capture(1m).Error.Code);
    }

    [Fact]
    public void Capture_cannot_exceed_what_is_still_blocked()
    {
        var deposit = NewDeposit();
        deposit.Capture(800m);

        Assert.Equal("Payments.Deposit.CaptureExceedsDeposit", deposit.Capture(300m).Error.Code);
        Assert.Equal(800m, deposit.CapturedAmount);
    }

    [Fact]
    public void Nothing_can_be_captured_after_release_and_release_is_idempotent()
    {
        var deposit = NewDeposit();
        deposit.Release(Now);

        Assert.Equal("Payments.Deposit.Closed", deposit.Capture(10m).Error.Code);
        Assert.True(deposit.Release(Now.AddHours(1)).IsSuccess);
        Assert.Equal(Now, deposit.ReleasedAt);
    }

    [Fact]
    public async Task Card_deposit_through_the_service_hold_capture_release()
    {
        var repository = new InMemoryPaymentsRepository();
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(Now);
        var service = new PaymentService(
            new PaymentMethodFactoryProvider([new CardPaymentFactory(new FakeStripeGatewayAdapter(new FakeStripeClient()), repository, clock)]),
            repository, Options.Create(new PaymentsOptions()));

        var hold = await service.PreAuthorizeDepositAsync(new DepositRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1000m, "MDL", PaymentMethod.Card, TestCards.Visa));
        Assert.True(hold.IsSuccess);
        var deposit = repository.Entities.OfType<Deposit>().Single();
        Assert.StartsWith("pi_", deposit.ExternalReference);

        Assert.True((await service.CaptureDepositAsync(hold.Value.HoldId, 450m, "Fuel + cleaning")).IsSuccess);
        Assert.Equal(450m, deposit.CapturedAmount);
        Assert.True(deposit.IsSettledByGateway); // Stripe released the rest when capturing

        Assert.True((await service.ReleaseDepositAsync(hold.Value.HoldId)).IsSuccess);
        Assert.Equal(DepositStatus.Released, deposit.Status);
    }

    [Fact]
    public async Task Card_deposit_with_insufficient_funds_is_refused()
    {
        var repository = new InMemoryPaymentsRepository();
        var service = new PaymentService(
            new PaymentMethodFactoryProvider([new CardPaymentFactory(new FakeStripeGatewayAdapter(new FakeStripeClient()), repository, Substitute.For<IClock>())]),
            repository, Options.Create(new PaymentsOptions()));

        var hold = await service.PreAuthorizeDepositAsync(new DepositRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1000m, "MDL", PaymentMethod.Card, TestCards.InsufficientFunds));

        Assert.Equal("Payments.Gateway.InsufficientFunds", hold.Error.Code);
        Assert.Empty(repository.Entities.OfType<Deposit>());
    }
}
