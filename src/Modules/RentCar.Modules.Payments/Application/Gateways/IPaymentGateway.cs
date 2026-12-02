namespace RentCar.Modules.Payments.Application.Gateways;

/// <summary>Our error vocabulary; every gateway's codes are mapped onto it.</summary>
public enum GatewayError
{
    None,
    Declined,
    InsufficientFunds,
    ExpiredCard,
    InvalidCard,
    NotFound,
    Unavailable
}

/// <param name="Amount">Major units (lei), 2 decimals.</param>
/// <param name="CardToken">A test card number or a token previously returned by the gateway.</param>
public sealed record GatewayPaymentRequest(decimal Amount, string Currency, string CardToken, string Reference, string Description);

/// <param name="TransactionId">Charge / authorisation / refund id at the gateway.</param>
/// <param name="CardToken">Reusable token for later charges of the same card.</param>
public sealed record GatewayResponse(bool Success, string? TransactionId, string? CardToken, GatewayError Error, string? Message)
{
    public static GatewayResponse Ok(string transactionId, string? cardToken = null) => new(true, transactionId, cardToken, GatewayError.None, null);

    public static GatewayResponse Fail(GatewayError error, string message) => new(false, null, null, error, message);
}

/// <summary>
/// ADAPTER pattern (spec §12, #4) — the target interface. The application only knows this; each external
/// gateway (with its own request/response formats, units and error codes) gets an adapter implementing it.
/// The active gateway is chosen in configuration (<c>Payments:Gateway</c>).
/// </summary>
public interface IPaymentGateway
{
    string Name { get; }

    Task<GatewayResponse> ChargeAsync(GatewayPaymentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Blocks the amount (deposit pre-authorisation).</summary>
    Task<GatewayResponse> AuthorizeAsync(GatewayPaymentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Takes part or all of an authorisation; the gateway releases the rest.</summary>
    Task<GatewayResponse> CaptureAsync(string authorizationId, decimal amount, string currency, CancellationToken cancellationToken = default);

    /// <summary>Cancels an authorisation that was never captured.</summary>
    Task<GatewayResponse> VoidAsync(string authorizationId, CancellationToken cancellationToken = default);

    Task<GatewayResponse> RefundAsync(string transactionId, decimal amount, string currency, CancellationToken cancellationToken = default);
}
