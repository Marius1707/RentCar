using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Results;

namespace RentCar.Modules.Identity.Application;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    Task<User?> GetByRefreshTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);

    Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    Task<bool> IdnpExistsAsync(string idnp, Guid? excludeUserId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<User> Items, int TotalCount)> ListClientsAsync(ClientListQuery query, CancellationToken cancellationToken = default);

    void Add(User user);

    // Loyalty
    Task<bool> LoyaltyAwardedAsync(Guid bookingId, CancellationToken cancellationToken = default);

    void AddLoyaltyTransaction(LoyaltyTransaction transaction);

    // Corporate accounts
    Task<CorporateAccount?> GetCorporateAccountAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CorporateAccount>> ListCorporateAccountsAsync(CancellationToken cancellationToken = default);

    Task<bool> CorporateIdnoExistsAsync(string idno, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<User>> ListCorporateDriversAsync(Guid corporateAccountId, CancellationToken cancellationToken = default);

    void AddCorporateAccount(CorporateAccount account);

    // Privacy
    Task<IReadOnlyList<User>> ListClientsWithDocumentPhotosAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LoyaltyTransaction>> ListLoyaltyTransactionsAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public sealed record AccessToken(string Token, DateTime ExpiresAt);

public sealed record IssuedRefreshToken(string Token, string TokenHash, DateTime ExpiresAt);

/// <summary>Creates signed JWT access tokens and opaque refresh tokens.</summary>
public interface IJwtTokenService
{
    AccessToken CreateAccessToken(User user);

    IssuedRefreshToken CreateRefreshToken();

    string HashRefreshToken(string refreshToken);
}

/// <summary>Bound from configuration section <c>Identity:Jwt</c>.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Identity:Jwt";

    public string Issuer { get; set; } = "RentCar";

    public string Audience { get; set; } = "RentCar";

    /// <summary>HMAC-SHA256 key, at least 32 bytes. Must come from secrets outside Development.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;

    public int RefreshTokenDays { get; set; } = 7;
}
