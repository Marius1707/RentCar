using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using RentCar.Modules.Identity.Application;

namespace RentCar.Modules.Identity.Infrastructure.Security;

/// <summary>
/// ASP.NET Core Data Protection: the TOTP secrets are encrypted at rest; the token between the password and the code step is
/// a time-limited protected payload (user id + purpose), so it cannot be forged or reused for the other purpose.
/// With several instances the key ring must be shared (Data Protection persisted to a common store).
/// </summary>
internal sealed class DataProtectionTwoFactorProtector(IDataProtectionProvider provider) : ITwoFactorProtector
{
    private readonly IDataProtector _secrets = provider.CreateProtector("RentCar.Identity.TotpSecret.v1");
    private readonly ITimeLimitedDataProtector _tokens = provider.CreateProtector("RentCar.Identity.TwoFactorToken.v1").ToTimeLimitedDataProtector();

    public string ProtectSecret(string secret) => _secrets.Protect(secret);

    public string UnprotectSecret(string protectedSecret) => _secrets.Unprotect(protectedSecret);

    public string CreateToken(Guid userId, TwoFactorTokenPurpose purpose, TimeSpan lifetime) => _tokens.Protect($"{purpose}|{userId:N}", lifetime);

    public Guid? ReadToken(string token, TwoFactorTokenPurpose purpose)
    {
        try
        {
            var parts = _tokens.Unprotect(token).Split('|');
            return parts.Length == 2 && parts[0] == purpose.ToString() && Guid.TryParseExact(parts[1], "N", out var id) ? id : null;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>The client's IP (after ForwardedHeaders).</summary>
internal sealed class HttpRequestOrigin(IHttpContextAccessor http) : IRequestOrigin
{
    public string? IpAddress => http.HttpContext?.Connection.RemoteIpAddress?.ToString();
}
