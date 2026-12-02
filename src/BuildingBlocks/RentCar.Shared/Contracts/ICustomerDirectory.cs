namespace RentCar.Shared.Contracts;

/// <summary>What other modules may know about a client (spec §5). Implemented by Identity.</summary>
/// <param name="IsCorporate">Driver of an active corporate (B2B) account with a valid framework contract.</param>
public sealed record CustomerInfo(
    Guid UserId,
    string Email,
    string FullName,
    DateOnly? DateOfBirth,
    DateOnly? LicenseIssuedOn,
    string? LicenseCategory,
    CustomerVerificationStatus VerificationStatus,
    bool IsBlacklisted,
    string? BlacklistReason,
    LoyaltyTier LoyaltyTier = LoyaltyTier.None,
    bool IsCorporate = false,
    Guid? CorporateAccountId = null,
    string? Phone = null);

/// <summary>A corporate client (B2B, spec §5): company, framework contract, monthly invoicing.</summary>
public sealed record CorporateAccountInfo(
    Guid Id,
    string CompanyName,
    string Idno,
    string BillingEmail,
    string? BillingAddress,
    string FrameworkContractNumber,
    bool MonthlyBilling,
    bool IsActive);

public interface ICustomerDirectory
{
    /// <summary>The client with this user id, or null if it does not exist or is not a client.</summary>
    Task<CustomerInfo?> GetCustomerAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<CorporateAccountInfo?> GetCorporateAccountAsync(Guid corporateAccountId, CancellationToken cancellationToken = default);

    /// <summary>Clients whose name, e-mail or phone contains <paramref name="text"/> (case-insensitive), at most <paramref name="max"/>. Used by the operators' booking search.</summary>
    Task<IReadOnlyList<Guid>> SearchCustomerIdsAsync(string text, int max = 200, CancellationToken cancellationToken = default);
}
