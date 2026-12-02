using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Payments.Application;
using RentCar.Modules.Payments.Application.Methods;
using RentCar.Modules.Payments.Domain;
using RentCar.Modules.Payments.Infrastructure.Gateways;
using RentCar.Modules.Payments.Infrastructure.Gateways.Maib;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Tests.Payments;

/// <summary>Abstract Factory: each family (Card, Cash, BankTransfer) through the real PaymentService.</summary>
public sealed class PaymentFamiliesTests
{
    private static readonly Guid PartnerId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid OperatorId = Guid.NewGuid();

    private readonly InMemoryPaymentsRepository _repository = new();
    private readonly ICustomerDirectory _customers = Substitute.For<ICustomerDirectory>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private ICurrentUser _currentUser = TestCurrentUser.Client();

    public PaymentFamiliesTests()
    {
        _clock.UtcNow.Returns(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc));
        _clock.Today.Returns(new DateOnly(2026, 11, 26));
        _customers.GetCustomerAsync(CustomerId, Arg.Any<CancellationToken>()).Returns(Customer(corporate: false));
    }

    private PaymentService Service() => new(
        new PaymentMethodFactoryProvider(Families()),
        _repository,
        Options.Create(new PaymentsOptions { MaxDepositAmount = 5000m }));

    private IEnumerable<IPaymentMethodFactory> Families() =>
    [
        new CardPaymentFactory(new FakeMaibGatewayAdapter(new FakeMaibEcommClient()), _repository, _clock),
        new CashPaymentFactory(_currentUser, _clock),
        new BankTransferPaymentFactory(_customers, _clock)
    ];

    private static ChargeRequest Charge(Guid bookingId, PaymentMethod method, decimal amount = 1200m, string? card = null) =>
        new(bookingId, PartnerId, CustomerId, amount, "MDL", method, "Rental payment", card);

    private static DepositRequest DepositOf(Guid bookingId, PaymentMethod method, string? card = null) =>
        new(bookingId, PartnerId, CustomerId, 1000m, "MDL", method, card);

    [Fact]
    public void Each_method_has_its_family_and_each_family_creates_its_three_products()
    {
        var provider = new PaymentMethodFactoryProvider(Families());

        foreach (var method in Enum.GetValues<PaymentMethod>())
        {
            var family = provider.For(method);
            Assert.Equal(method, family.Method);
            Assert.NotNull(family.CreateProcessor());
            Assert.NotNull(family.CreateDepositHandler());
            Assert.NotNull(family.CreateRefundHandler());
        }

        Assert.Contains("Card", provider.For(PaymentMethod.Card).CreateProcessor().GetType().Name);
        Assert.Contains("Cash", provider.For(PaymentMethod.Cash).CreateDepositHandler().GetType().Name);
        Assert.Contains("FrameworkContract", provider.For(PaymentMethod.BankTransfer).CreateDepositHandler().GetType().Name);
    }

    // ---- Card ----

    [Fact]
    public async Task Card_payment_is_completed_at_the_gateway_and_the_same_card_is_reused()
    {
        var bookingId = Guid.NewGuid();

        var first = await Service().ChargeAsync(Charge(bookingId, PaymentMethod.Card, card: TestCards.Visa));
        var extension = await Service().ChargeAsync(Charge(bookingId, PaymentMethod.Card, 425m)); // no card sent: token on file

        Assert.Equal(PaymentOutcome.Completed, first.Value.Outcome);
        Assert.Equal(PaymentOutcome.Completed, extension.Value.Outcome);
        var payments = _repository.Entities.OfType<Payment>().ToList();
        Assert.All(payments, p => Assert.Equal("MAIB", p.Gateway));
        Assert.All(payments, p => Assert.StartsWith("MAIB-RECC-", p.CardToken));
    }

    [Fact]
    public async Task Declined_card_fails_and_the_attempt_is_stored()
    {
        var result = await Service().ChargeAsync(Charge(Guid.NewGuid(), PaymentMethod.Card, card: TestCards.Declined));

        Assert.Equal("Payments.Gateway.Declined", result.Error.Code);
        Assert.Equal(PaymentStatus.Failed, Assert.Single(_repository.Entities.OfType<Payment>()).Status);
    }

    [Fact]
    public async Task Card_without_a_card_on_file_is_refused()
    {
        Assert.Equal("Payments.CardTokenRequired", (await Service().ChargeAsync(Charge(Guid.NewGuid(), PaymentMethod.Card))).Error.Code);
    }

    [Fact]
    public async Task Card_refund_goes_back_through_the_gateway()
    {
        var bookingId = Guid.NewGuid();
        await Service().ChargeAsync(Charge(bookingId, PaymentMethod.Card, card: TestCards.Visa));

        Assert.True((await Service().RefundAsync(bookingId, 600m, "MDL", "Cancelled")).IsSuccess);

        var refund = Assert.Single(_repository.Entities.OfType<Refund>());
        Assert.Equal(RefundStatus.Completed, refund.Status);
        Assert.Equal(PaymentStatus.PartiallyRefunded, _repository.Entities.OfType<Payment>().Single().Status);
    }

    // ---- Cash ----

    [Fact]
    public async Task Cash_payment_stays_pending_until_an_operator_confirms_it()
    {
        var receipt = await Service().ChargeAsync(Charge(Guid.NewGuid(), PaymentMethod.Cash));

        Assert.Equal(PaymentOutcome.Pending, receipt.Value.Outcome);
        var payment = _repository.Entities.OfType<Payment>().Single();
        Assert.StartsWith("CASH-", payment.ExternalReference);

        Assert.True(payment.Confirm(OperatorId, _clock.UtcNow).IsSuccess);
        Assert.Equal(PaymentStatus.Completed, payment.Status);
        Assert.Equal("Payments.Payment.NotPending", payment.Confirm(OperatorId, _clock.UtcNow).Error.Code);
    }

    [Fact]
    public async Task Cash_deposit_must_be_taken_by_an_operator_at_the_counter()
    {
        Assert.Equal("Payments.CashNeedsOperator", (await Service().PreAuthorizeDepositAsync(DepositOf(Guid.NewGuid(), PaymentMethod.Cash))).Error.Code);

        _currentUser = new TestCurrentUser(UserRole.Operator, PartnerId, OperatorId);
        var hold = await Service().PreAuthorizeDepositAsync(DepositOf(Guid.NewGuid(), PaymentMethod.Cash));

        Assert.True(hold.IsSuccess);
        Assert.Equal(OperatorId, _repository.Entities.OfType<Deposit>().Single().ConfirmedBy);
    }

    [Fact]
    public async Task Refunding_an_unpaid_cash_booking_only_reduces_what_is_expected()
    {
        var bookingId = Guid.NewGuid();
        await Service().ChargeAsync(Charge(bookingId, PaymentMethod.Cash, 1200m));

        await Service().RefundAsync(bookingId, 600m, "MDL", "50% cancellation penalty");

        var payment = _repository.Entities.OfType<Payment>().Single();
        Assert.Equal(600m, payment.Amount);              // the client still owes the penalty
        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Empty(_repository.Entities.OfType<Refund>()); // no money goes out
    }

    [Fact]
    public async Task Cash_refund_of_a_received_payment_is_paid_out_at_the_counter()
    {
        var bookingId = Guid.NewGuid();
        await Service().ChargeAsync(Charge(bookingId, PaymentMethod.Cash));
        _repository.Entities.OfType<Payment>().Single().Confirm(OperatorId, _clock.UtcNow);

        await Service().RefundAsync(bookingId, 1200m, "MDL", "Rejected");

        var refund = _repository.Entities.OfType<Refund>().Single();
        Assert.Equal(RefundStatus.Pending, refund.Status);
        Assert.StartsWith("CASH-OUT-", refund.ExternalReference);
        Assert.True(refund.Confirm(OperatorId, _clock.UtcNow).IsSuccess);
    }

    // ---- Bank transfer (B2B) ----

    [Fact]
    public async Task Bank_transfer_is_only_for_corporate_clients()
    {
        Assert.Equal("Payments.BankTransferB2BOnly", (await Service().ChargeAsync(Charge(Guid.NewGuid(), PaymentMethod.BankTransfer))).Error.Code);
    }

    [Fact]
    public async Task Bank_transfer_stays_pending_and_the_deposit_is_covered_by_the_framework_contract()
    {
        var accountId = Guid.NewGuid();
        _customers.GetCustomerAsync(CustomerId, Arg.Any<CancellationToken>()).Returns(Customer(corporate: true, accountId));
        _customers.GetCorporateAccountAsync(accountId, Arg.Any<CancellationToken>())
            .Returns(new CorporateAccountInfo(accountId, "Logistic SRL", "1009600000001", "acc@logistic.md", null, "FC-2026-07", true, true));
        var bookingId = Guid.NewGuid();

        var receipt = await Service().ChargeAsync(Charge(bookingId, PaymentMethod.BankTransfer));
        var hold = await Service().PreAuthorizeDepositAsync(DepositOf(bookingId, PaymentMethod.BankTransfer));

        Assert.Equal(PaymentOutcome.Pending, receipt.Value.Outcome);
        Assert.StartsWith("TRF-202611-", _repository.Entities.OfType<Payment>().Single().ExternalReference);
        Assert.Equal("FRAMEWORK-FC-2026-07", _repository.Entities.OfType<Deposit>().Single(d => d.Id == hold.Value.HoldId).ExternalReference);
    }

    // ---- Limits ----

    [Fact]
    public async Task Refund_cannot_exceed_what_was_paid()
    {
        var bookingId = Guid.NewGuid();
        await Service().ChargeAsync(Charge(bookingId, PaymentMethod.Card, 100m, TestCards.Visa));

        Assert.Equal("Payments.RefundExceedsPaid", (await Service().RefundAsync(bookingId, 150m, "MDL", "x")).Error.Code);
    }

    [Fact]
    public async Task Deposit_above_the_limit_cannot_be_covered()
    {
        Assert.True(await Service().CanCoverDepositAsync(CustomerId, 5000m, "MDL"));
        Assert.False(await Service().CanCoverDepositAsync(CustomerId, 5000.01m, "MDL"));
    }

    private static CustomerInfo Customer(bool corporate, Guid? accountId = null) =>
        new(CustomerId, "c@x.md", "Client", null, null, "B", CustomerVerificationStatus.Approved, false, null,
            LoyaltyTier.None, corporate, corporate ? accountId : null);
}
