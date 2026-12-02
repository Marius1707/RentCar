namespace RentCar.Modules.Payments.Infrastructure.Gateways;

/// <summary>Test card numbers understood by the simulated gateways. No real card data ever reaches them.</summary>
public static class TestCards
{
    public const string Visa = "4242424242424242";
    public const string Mastercard = "5555555555554444";
    public const string Declined = "4000000000000002";
    public const string InsufficientFunds = "4000000000009995";
    public const string Expired = "4000000000000069";

    public enum Outcome
    {
        Approved,
        Declined,
        InsufficientFunds,
        Expired,
        Invalid
    }

    public static Outcome Evaluate(string? pan) => pan switch
    {
        Declined => Outcome.Declined,
        InsufficientFunds => Outcome.InsufficientFunds,
        Expired => Outcome.Expired,
        { Length: 16 } when pan.All(char.IsDigit) && (pan[0] == '4' || pan[0] == '5') => Outcome.Approved,
        _ => Outcome.Invalid
    };
}
