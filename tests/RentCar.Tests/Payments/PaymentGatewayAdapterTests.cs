using RentCar.Modules.Payments.Application.Gateways;
using RentCar.Modules.Payments.Infrastructure.Gateways;
using RentCar.Modules.Payments.Infrastructure.Gateways.Maib;
using RentCar.Modules.Payments.Infrastructure.Gateways.Stripe;

namespace RentCar.Tests.Payments;

/// <summary>Both adapters must behave the same through <see cref="IPaymentGateway"/>, whatever their external API.</summary>
public sealed class PaymentGatewayAdapterTests
{
    public static TheoryData<string> Gateways() => ["MAIB", "Stripe"];

    private static IPaymentGateway Create(string name) => name == "Stripe"
        ? new FakeStripeGatewayAdapter(new FakeStripeClient())
        : new FakeMaibGatewayAdapter(new FakeMaibEcommClient());

    private static GatewayPaymentRequest Request(string card, decimal amount = 1155.50m) =>
        new(amount, "MDL", card, "booking-1", "Rental");

    [Theory]
    [MemberData(nameof(Gateways))]
    public async Task Approved_card_is_charged_and_returns_a_reusable_token(string gateway)
    {
        var adapter = Create(gateway);

        var first = await adapter.ChargeAsync(Request(TestCards.Visa));
        Assert.True(first.Success, first.Message);
        Assert.False(string.IsNullOrEmpty(first.TransactionId));
        Assert.NotNull(first.CardToken);
        Assert.NotEqual(TestCards.Visa, first.CardToken); // the token is not the card number
        Assert.Equal(gateway, adapter.Name);

        var again = await adapter.ChargeAsync(Request(first.CardToken!, 425m));
        Assert.True(again.Success, again.Message);
    }

    [Theory]
    [InlineData("MAIB", TestCards.Declined, GatewayError.Declined)]
    [InlineData("MAIB", TestCards.InsufficientFunds, GatewayError.InsufficientFunds)]
    [InlineData("MAIB", TestCards.Expired, GatewayError.ExpiredCard)]
    [InlineData("MAIB", "1234", GatewayError.InvalidCard)]
    [InlineData("Stripe", TestCards.Declined, GatewayError.Declined)]
    [InlineData("Stripe", TestCards.InsufficientFunds, GatewayError.InsufficientFunds)]
    [InlineData("Stripe", TestCards.Expired, GatewayError.ExpiredCard)]
    [InlineData("Stripe", "1234", GatewayError.InvalidCard)]
    public async Task Gateway_specific_error_codes_are_mapped_to_our_errors(string gateway, string card, GatewayError expected)
    {
        var response = await Create(gateway).ChargeAsync(Request(card));

        Assert.False(response.Success);
        Assert.Equal(expected, response.Error);
        Assert.Contains(gateway, response.Message);
    }

    [Fact]
    public async Task Maib_reports_its_own_result_codes_and_stripe_its_own_exception_codes()
    {
        var maib = await new FakeMaibEcommClient().ExecuteAsync(new MaibRequest { amount = "10.00", card_pan = TestCards.InsufficientFunds });
        Assert.Equal(("DECLINED", "116"), (maib.RESULT, maib.RESULT_CODE));

        var stripe = await Assert.ThrowsAsync<StripeException>(() => new FakeStripeClient().CreatePaymentIntentAsync(
            new StripePaymentIntentCreateOptions { Amount = 1000, PaymentMethod = "pm_card_" + TestCards.InsufficientFunds }));
        Assert.Equal(("card_declined", "insufficient_funds"), (stripe.Code, stripe.DeclineCode));
    }

    [Fact]
    public async Task Stripe_adapter_converts_lei_to_minor_units()
    {
        // 0.99 MDL → 99 bani, below Stripe's minimum of 100 → refused; 1.00 → 100 → accepted.
        var adapter = Create("Stripe");

        Assert.Equal(GatewayError.Unavailable, (await adapter.ChargeAsync(Request(TestCards.Visa, 0.99m))).Error);
        Assert.True((await adapter.ChargeAsync(Request(TestCards.Visa, 1.00m))).Success);
    }

    [Theory]
    [MemberData(nameof(Gateways))]
    public async Task Authorize_then_capture_and_refund(string gateway)
    {
        var adapter = Create(gateway);

        var hold = await adapter.AuthorizeAsync(Request(TestCards.Mastercard, 1000m));
        Assert.True(hold.Success, hold.Message);

        Assert.True((await adapter.CaptureAsync(hold.TransactionId!, 300m, "MDL")).Success);
        Assert.True((await adapter.RefundAsync(hold.TransactionId!, 100m, "MDL")).Success);
    }

    [Theory]
    [MemberData(nameof(Gateways))]
    public async Task Unknown_transactions_are_reported_as_not_found(string gateway)
    {
        var adapter = Create(gateway);

        Assert.Equal(GatewayError.NotFound, (await adapter.CaptureAsync("does-not-exist", 10m, "MDL")).Error);
        Assert.Equal(GatewayError.NotFound, (await adapter.RefundAsync("does-not-exist", 10m, "MDL")).Error);
    }
}
