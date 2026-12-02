using System.Globalization;
using RentCar.Modules.Payments.Application.Gateways;

namespace RentCar.Modules.Payments.Infrastructure.Gateways.Maib;

// ---------- Simulated "external SDK" (MAIB e-commerce style). Not our code style on purpose. ----------

/// <summary>Command letters as in a classic ECOMM API: v = sale (SMS), a = authorise (DMS), t = complete, r = reverse.</summary>
public sealed class MaibRequest
{
    public string command { get; init; } = "v";

    /// <summary>Major units as text, two decimals: "1155.00".</summary>
    public string amount { get; init; } = "0.00";

    /// <summary>ISO 4217 numeric: 498 = MDL.</summary>
    public int currency { get; init; } = 498;

    public string? card_pan { get; init; }

    public string? recc_pwd_id { get; init; }

    public string? trans_id { get; init; }

    public string? description { get; init; }

    public string client_ip_addr { get; init; } = "127.0.0.1";
}

public sealed class MaibResponse
{
    /// <summary>"OK", "FAILED", "DECLINED", "REVERSED".</summary>
    public string RESULT { get; init; } = "FAILED";

    /// <summary>"000" approved, "05" do not honour, "116" insufficient funds, "101" expired card, "14" invalid card, "911" unavailable.</summary>
    public string RESULT_CODE { get; init; } = "911";

    public string? TRANSACTION_ID { get; init; }

    public string? RECC_PWD_ID { get; init; }

    public string? error { get; init; }
}

/// <summary>Simulated MAIB client: deterministic, stateless, no network.</summary>
public sealed class FakeMaibEcommClient
{
    private const string TokenPrefix = "MAIB-RECC-";

    public Task<MaibResponse> ExecuteAsync(MaibRequest request, CancellationToken cancellationToken = default)
    {
        if (!decimal.TryParse(request.amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
        {
            return Respond(new MaibResponse { RESULT = "FAILED", RESULT_CODE = "911", error = "wrong amount" });
        }

        if (request.command is "t" or "r")
        {
            return Respond(request.trans_id?.StartsWith("MAIB-", StringComparison.Ordinal) == true
                ? new MaibResponse { RESULT = request.command == "r" ? "REVERSED" : "OK", RESULT_CODE = "000", TRANSACTION_ID = request.trans_id }
                : new MaibResponse { RESULT = "FAILED", RESULT_CODE = "911", error = "transaction not found" });
        }

        var pan = request.recc_pwd_id?.StartsWith(TokenPrefix, StringComparison.Ordinal) == true
            ? request.recc_pwd_id[TokenPrefix.Length..]
            : request.card_pan;

        return Respond(TestCards.Evaluate(pan) switch
        {
            TestCards.Outcome.Approved => new MaibResponse
            {
                RESULT = "OK",
                RESULT_CODE = "000",
                TRANSACTION_ID = $"MAIB-{Guid.NewGuid():N}"[..21].ToUpperInvariant(),
                RECC_PWD_ID = TokenPrefix + pan
            },
            TestCards.Outcome.InsufficientFunds => new MaibResponse { RESULT = "DECLINED", RESULT_CODE = "116" },
            TestCards.Outcome.Expired => new MaibResponse { RESULT = "DECLINED", RESULT_CODE = "101" },
            TestCards.Outcome.Declined => new MaibResponse { RESULT = "DECLINED", RESULT_CODE = "05" },
            _ => new MaibResponse { RESULT = "FAILED", RESULT_CODE = "14", error = "invalid card number" }
        });
    }

    private static Task<MaibResponse> Respond(MaibResponse response) => Task.FromResult(response);
}

// ---------- Adapter ----------

/// <summary>ADAPTER: MAIB's text amounts, numeric currency codes and RESULT_CODEs → <see cref="IPaymentGateway"/>.</summary>
public sealed class FakeMaibGatewayAdapter(FakeMaibEcommClient client) : IPaymentGateway
{
    private static readonly Dictionary<string, int> CurrencyCodes = new() { ["MDL"] = 498, ["EUR"] = 978, ["USD"] = 840, ["RON"] = 946 };

    public string Name => "MAIB";

    public Task<GatewayResponse> ChargeAsync(GatewayPaymentRequest request, CancellationToken cancellationToken = default) =>
        SendAsync("v", request, cancellationToken);

    public Task<GatewayResponse> AuthorizeAsync(GatewayPaymentRequest request, CancellationToken cancellationToken = default) =>
        SendAsync("a", request, cancellationToken);

    public async Task<GatewayResponse> CaptureAsync(string authorizationId, decimal amount, string currency, CancellationToken cancellationToken = default) =>
        Map(await client.ExecuteAsync(new MaibRequest { command = "t", trans_id = authorizationId, amount = Amount(amount), currency = Currency(currency) }, cancellationToken), null);

    public async Task<GatewayResponse> VoidAsync(string authorizationId, CancellationToken cancellationToken = default) =>
        Map(await client.ExecuteAsync(new MaibRequest { command = "r", trans_id = authorizationId, amount = "0.01" }, cancellationToken), null);

    public async Task<GatewayResponse> RefundAsync(string transactionId, decimal amount, string currency, CancellationToken cancellationToken = default) =>
        Map(await client.ExecuteAsync(new MaibRequest { command = "r", trans_id = transactionId, amount = Amount(amount), currency = Currency(currency) }, cancellationToken), null);

    private async Task<GatewayResponse> SendAsync(string command, GatewayPaymentRequest request, CancellationToken cancellationToken)
    {
        var isToken = request.CardToken.StartsWith("MAIB-RECC-", StringComparison.Ordinal);
        var response = await client.ExecuteAsync(new MaibRequest
        {
            command = command,
            amount = Amount(request.Amount),
            currency = Currency(request.Currency),
            card_pan = isToken ? null : request.CardToken,
            recc_pwd_id = isToken ? request.CardToken : null,
            description = $"{request.Reference} {request.Description}"
        }, cancellationToken);

        return Map(response, response.RECC_PWD_ID);
    }

    private static GatewayResponse Map(MaibResponse r, string? token) =>
        r.RESULT_CODE == "000"
            ? GatewayResponse.Ok(r.TRANSACTION_ID!, token)
            : GatewayResponse.Fail(r.RESULT_CODE switch
            {
                "116" => GatewayError.InsufficientFunds,
                "101" => GatewayError.ExpiredCard,
                "05" => GatewayError.Declined,
                "14" => GatewayError.InvalidCard,
                _ when r.error?.Contains("not found") == true => GatewayError.NotFound,
                _ => GatewayError.Unavailable
            }, $"MAIB {r.RESULT} ({r.RESULT_CODE}){(r.error is null ? string.Empty : ": " + r.error)}");

    private static string Amount(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static int Currency(string currency) => CurrencyCodes.TryGetValue(currency.ToUpperInvariant(), out var code) ? code : 498;
}
