namespace RentCar.Shared.Api;

/// <summary>
/// Names of the rate-limiting policies (configured by the host from <c>RateLimiting:*</c>). Modules put them on their endpoints
/// with <c>[EnableRateLimiting(RateLimitPolicies.Auth)]</c>.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>Login, registration, 2FA, token refresh: per IP.</summary>
    public const string Auth = "auth";

    /// <summary>Requests for a one-time code (contracts, inspections): per client (or IP when anonymous); a per-IP limit applies on top.</summary>
    public const string Otp = "otp";

    /// <summary>Anonymous public endpoints (price quote, availability): per IP.</summary>
    public const string Public = "public";
}
