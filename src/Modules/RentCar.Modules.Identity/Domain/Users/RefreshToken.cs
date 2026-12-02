using RentCar.Shared.Domain;

namespace RentCar.Modules.Identity.Domain.Users;

/// <summary>Refresh token of a user. Only the SHA-256 hash is stored, never the token itself.</summary>
public sealed class RefreshToken : BaseEntity
{
    private RefreshToken()
    {
        // EF Core
    }

    internal RefreshToken(Guid userId, string tokenHash, DateTime expiresAt)
    {
        UserId = userId;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
    }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; } = null!;

    public DateTime ExpiresAt { get; private set; }

    public DateTime? RevokedAt { get; private set; }

    /// <summary>Hash of the token that replaced this one on rotation.</summary>
    public string? ReplacedByTokenHash { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public bool IsActive(DateTime utcNow) => !IsRevoked && utcNow < ExpiresAt;

    internal void Revoke(DateTime utcNow, string? replacedByTokenHash = null)
    {
        RevokedAt ??= utcNow;
        ReplacedByTokenHash ??= replacedByTokenHash;
    }
}
