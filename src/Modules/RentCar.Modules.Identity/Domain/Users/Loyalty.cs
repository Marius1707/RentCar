using RentCar.Shared.Domain;

namespace RentCar.Modules.Identity.Domain.Users;

/// <summary>
/// Loyalty programme rules (spec §5), bound from <c>Identity:Loyalty</c>. Default: 1 point per 10 MDL paid;
/// Bronze from the first points, Silver from 1 000, Gold from 3 000.
/// </summary>
public sealed class LoyaltyProgram
{
    public const string SectionName = "Identity:Loyalty";

    public decimal PointsPerCurrencyUnit { get; set; } = 0.1m;

    public int SilverThreshold { get; set; } = 1000;

    public int GoldThreshold { get; set; } = 3000;

    public int PointsFor(decimal amountPaid) => amountPaid <= 0 ? 0 : (int)Math.Floor(amountPaid * PointsPerCurrencyUnit);

    public LoyaltyTier TierFor(int points) => points switch
    {
        _ when points >= GoldThreshold => LoyaltyTier.Gold,
        _ when points >= SilverThreshold => LoyaltyTier.Silver,
        > 0 => LoyaltyTier.Bronze,
        _ => LoyaltyTier.None
    };
}

/// <summary>Points awarded for one booking — makes awarding idempotent (the event may be delivered twice).</summary>
public sealed class LoyaltyTransaction : BaseEntity
{
    private LoyaltyTransaction()
    {
        // EF Core
    }

    public LoyaltyTransaction(Guid userId, Guid bookingId, int points, DateTime awardedAt)
    {
        UserId = userId;
        BookingId = bookingId;
        Points = points;
        AwardedAt = awardedAt;
    }

    public Guid UserId { get; private set; }

    public Guid BookingId { get; private set; }

    public int Points { get; private set; }

    public DateTime AwardedAt { get; private set; }
}

/// <summary>Corporate client (B2B, spec §5): company with several drivers, framework contract, monthly invoicing.</summary>
public sealed class CorporateAccount : AggregateRoot
{
    private CorporateAccount()
    {
        // EF Core
    }

    public string CompanyName { get; private set; } = null!;

    /// <summary>Company fiscal code (13 digits).</summary>
    public string Idno { get; private set; } = null!;

    public string BillingEmail { get; private set; } = null!;

    public string? BillingAddress { get; private set; }

    public string FrameworkContractNumber { get; private set; } = null!;

    public DateOnly ContractStart { get; private set; }

    public DateOnly? ContractEnd { get; private set; }

    public bool MonthlyBilling { get; private set; }

    public bool IsActive { get; private set; }

    public static CorporateAccount Create(string companyName, string idno, string billingEmail, string? billingAddress,
        string frameworkContractNumber, DateOnly contractStart, DateOnly? contractEnd, bool monthlyBilling)
    {
        var account = new CorporateAccount { Idno = idno.Trim(), IsActive = true };
        account.Update(companyName, billingEmail, billingAddress, frameworkContractNumber, contractStart, contractEnd, monthlyBilling, isActive: true);
        return account;
    }

    public void Update(string companyName, string billingEmail, string? billingAddress, string frameworkContractNumber,
        DateOnly contractStart, DateOnly? contractEnd, bool monthlyBilling, bool isActive)
    {
        CompanyName = companyName.Trim();
        BillingEmail = billingEmail.Trim().ToLowerInvariant();
        BillingAddress = string.IsNullOrWhiteSpace(billingAddress) ? null : billingAddress.Trim();
        FrameworkContractNumber = frameworkContractNumber.Trim();
        ContractStart = contractStart;
        ContractEnd = contractEnd;
        MonthlyBilling = monthlyBilling;
        IsActive = isActive;
    }

    /// <summary>Active and the framework contract covers <paramref name="date"/>.</summary>
    public bool IsValidOn(DateOnly date) => IsActive && ContractStart <= date && (ContractEnd is null || date <= ContractEnd);
}
