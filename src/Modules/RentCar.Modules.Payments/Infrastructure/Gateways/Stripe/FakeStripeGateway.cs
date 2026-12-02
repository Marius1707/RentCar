using RentCar.Modules.Payments.Application.Gateways;

namespace RentCar.Modules.Payments.Infrastructure.Gateways.Stripe;

// ---------- Simulated "external SDK" (Stripe style): minor units, lower-case currency, exceptions for errors. ----------

public sealed class StripePaymentIntentCreateOptions
{
    /// <summary>Minor units (bani): 1155.00 MDL → 115500.</summary>
    public long Amount { get; init; }

    /// <summary>Lower-case ISO code: "mdl".</summary>
    public string Currency { get; init; } = "mdl";

    /// <summary>"pm_card_4242424242424242" style payment method id.</summary>
    public string PaymentMethod { get; init; } = null!;

    /// <summary>"automatic" (charge) or "manual" (authorise, capture later).</summary>
    public string CaptureMethod { get; init; } = "automatic";

    public Dictionary<string, string> Metadata { get; init; } = [];
}

public sealed class StripePaymentIntent
{
    public string Id { get; init; } = null!;

    /// <summary>"succeeded", "requires_capture", "canceled".</summary>
    public string Status { get; init; } = null!;

    public long Amount { get; init; }

    public long AmountReceived { get; init; }

    public string? PaymentMethod { get; init; }
}

public sealed class StripeRefund
{
    public string Id { get; init; } = null!;

    public string Status { get; init; } = null!;

    public long Amount { get; init; }
}

/// <summary>Stripe signals failures with exceptions carrying a code and, for cards, a decline code.</summary>
public sealed class StripeException(string code, string? declineCode, string message) : Exception(message)
{
    /// <summary>"card_declined", "expired_card", "incorrect_number", "resource_missing", "amount_too_small".</summary>
    public string Code { get; } = code;

    /// <summary>"insufficient_funds", "generic_decline".</summary>
    public string? DeclineCode { get; } = declineCode;
}

/// <summary>Simulated Stripe client: deterministic, stateless, no network.</summary>
public sealed class FakeStripeClient
{
    private const string MethodPrefix = "pm_card_";

    public Task<StripePaymentIntent> CreatePaymentIntentAsync(StripePaymentIntentCreateOptions options, CancellationToken cancellationToken = default)
    {
        if (options.Amount < 100)
        {
            throw new StripeException("amount_too_small", null, "Amount must be at least 1.00.");
        }

        var pan = options.PaymentMethod.StartsWith(MethodPrefix, StringComparison.Ordinal) ? options.PaymentMethod[MethodPrefix.Length..] : null;
        switch (TestCards.Evaluate(pan))
        {
            case TestCards.Outcome.Declined: throw new StripeException("card_declined", "generic_decline", "Your card was declined.");
            case TestCards.Outcome.InsufficientFunds: throw new StripeException("card_declined", "insufficient_funds", "Your card has insufficient funds.");
            case TestCards.Outcome.Expired: throw new StripeException("expired_card", null, "Your card has expired.");
            case TestCards.Outcome.Invalid: throw new StripeException("incorrect_number", null, "Your card number is incorrect.");
        }

        var manual = options.CaptureMethod == "manual";
        return Task.FromResult(new StripePaymentIntent
        {
            Id = $"pi_{Guid.NewGuid():N}"[..27],
            Status = manual ? "requires_capture" : "succeeded",
            Amount = options.Amount,
            AmountReceived = manual ? 0 : options.Amount,
            PaymentMethod = options.PaymentMethod
        });
    }

    public Task<StripePaymentIntent> CapturePaymentIntentAsync(string id, long amountToCapture, CancellationToken cancellationToken = default) =>
        Task.FromResult(new StripePaymentIntent { Id = Existing(id), Status = "succeeded", Amount = amountToCapture, AmountReceived = amountToCapture });

    public Task<StripePaymentIntent> CancelPaymentIntentAsync(string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(new StripePaymentIntent { Id = Existing(id), Status = "canceled" });

    public Task<StripeRefund> CreateRefundAsync(string paymentIntentId, long amount, CancellationToken cancellationToken = default)
    {
        Existing(paymentIntentId);
        return Task.FromResult(new StripeRefund { Id = $"re_{Guid.NewGuid():N}"[..27], Status = "succeeded", Amount = amount });
    }

    private static string Existing(string id) =>
        id.StartsWith("pi_", StringComparison.Ordinal) ? id : throw new StripeException("resource_missing", null, $"No such payment_intent: '{id}'");
}

// ---------- Adapter ----------

/// <summary>ADAPTER: Stripe's minor units, lower-case currencies, payment-method ids and exceptions → <see cref="IPaymentGateway"/>.</summary>
public sealed class FakeStripeGatewayAdapter(FakeStripeClient client) : IPaymentGateway
{
    public string Name => "Stripe";

    public Task<GatewayResponse> ChargeAsync(GatewayPaymentRequest request, CancellationToken cancellationToken = default) =>
        CreateAsync(request, "automatic", cancellationToken);

    public Task<GatewayResponse> AuthorizeAsync(GatewayPaymentRequest request, CancellationToken cancellationToken = default) =>
        CreateAsync(request, "manual", cancellationToken);

    public Task<GatewayResponse> CaptureAsync(string authorizationId, decimal amount, string currency, CancellationToken cancellationToken = default) =>
        Call(async () => GatewayResponse.Ok((await client.CapturePaymentIntentAsync(authorizationId, ToMinor(amount), cancellationToken)).Id));

    public Task<GatewayResponse> VoidAsync(string authorizationId, CancellationToken cancellationToken = default) =>
        Call(async () => GatewayResponse.Ok((await client.CancelPaymentIntentAsync(authorizationId, cancellationToken)).Id));

    public Task<GatewayResponse> RefundAsync(string transactionId, decimal amount, string currency, CancellationToken cancellationToken = default) =>
        Call(async () => GatewayResponse.Ok((await client.CreateRefundAsync(transactionId, ToMinor(amount), cancellationToken)).Id));

    private Task<GatewayResponse> CreateAsync(GatewayPaymentRequest request, string captureMethod, CancellationToken cancellationToken) =>
        Call(async () =>
        {
            var paymentMethod = request.CardToken.StartsWith("pm_", StringComparison.Ordinal) ? request.CardToken : $"pm_card_{request.CardToken}";
            var intent = await client.CreatePaymentIntentAsync(new StripePaymentIntentCreateOptions
            {
                Amount = ToMinor(request.Amount),
                Currency = request.Currency.ToLowerInvariant(),
                PaymentMethod = paymentMethod,
                CaptureMethod = captureMethod,
                Metadata = new Dictionary<string, string> { ["reference"] = request.Reference, ["description"] = request.Description }
            }, cancellationToken);
            return GatewayResponse.Ok(intent.Id, intent.PaymentMethod);
        });

    private static async Task<GatewayResponse> Call(Func<Task<GatewayResponse>> call)
    {
        try
        {
            return await call();
        }
        catch (StripeException ex)
        {
            return GatewayResponse.Fail((ex.Code, ex.DeclineCode) switch
            {
                ("card_declined", "insufficient_funds") => GatewayError.InsufficientFunds,
                ("card_declined", _) => GatewayError.Declined,
                ("expired_card", _) => GatewayError.ExpiredCard,
                ("incorrect_number", _) => GatewayError.InvalidCard,
                ("resource_missing", _) => GatewayError.NotFound,
                _ => GatewayError.Unavailable
            }, $"Stripe {ex.Code}{(ex.DeclineCode is null ? string.Empty : "/" + ex.DeclineCode)}: {ex.Message}");
        }
    }

    /// <summary>MDL has 2 decimals (bani): lei × 100.</summary>
    private static long ToMinor(decimal amount) => (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
}
