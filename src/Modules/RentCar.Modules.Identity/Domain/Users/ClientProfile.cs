namespace RentCar.Modules.Identity.Domain.Users;

public enum VerificationStatus
{
    Pending,
    Approved,
    Rejected
}

/// <summary>Client personal and driving-licence data (spec §5).</summary>
public sealed record ClientProfileDetails(
    string Phone,
    string Idnp,
    DateOnly DateOfBirth,
    string LicenseNumber,
    string LicenseCategory,
    DateOnly LicenseIssuedOn);

/// <summary>
/// Client profile, owned by <see cref="User"/>. Holds the document verification status
/// (set by an Operator) and the blacklist entry (set by an Admin).
/// </summary>
public sealed class ClientProfile
{
    private ClientProfile()
    {
        // EF Core
    }

    internal ClientProfile(ClientProfileDetails details)
    {
        Apply(details);
        VerificationStatus = VerificationStatus.Pending;
    }

    public string Phone { get; private set; } = null!;

    /// <summary>Personal identification number (IDNP, 13 digits).</summary>
    public string Idnp { get; private set; } = null!;

    public DateOnly DateOfBirth { get; private set; }

    public string LicenseNumber { get; private set; } = null!;

    /// <summary>Licence categories, e.g. "B" or "B,C".</summary>
    public string LicenseCategory { get; private set; } = null!;

    public DateOnly LicenseIssuedOn { get; private set; }

    public VerificationStatus VerificationStatus { get; private set; }

    /// <summary>Reason given by the operator when the documents were rejected.</summary>
    public string? VerificationNote { get; private set; }

    public Guid? VerifiedBy { get; private set; }

    public DateTime? VerifiedAt { get; private set; }

    public bool IsBlacklisted { get; private set; }

    public string? BlacklistReason { get; private set; }

    public DateTime? BlacklistedAt { get; private set; }

    public Guid? BlacklistedBy { get; private set; }

    /// <summary>Points earned from completed rentals (spec §5).</summary>
    public int LoyaltyPoints { get; private set; }

    public LoyaltyTier LoyaltyTier { get; private set; }

    /// <summary>Corporate (B2B) account this client drives for, if any.</summary>
    public Guid? CorporateAccountId { get; private set; }

    public int AgeOn(DateOnly date) => FullYearsBetween(DateOfBirth, date);

    internal void AddLoyaltyPoints(int points, LoyaltyProgram program)
    {
        LoyaltyPoints += points;
        LoyaltyTier = program.TierFor(LoyaltyPoints);
    }

    internal void SetCorporateAccount(Guid? corporateAccountId) => CorporateAccountId = corporateAccountId;

    public int LicenseYearsOn(DateOnly date) => FullYearsBetween(LicenseIssuedOn, date);

    /// <summary>Updates the data. Any change to identity or licence data sends the documents back to review.</summary>
    internal void Update(ClientProfileDetails details)
    {
        var documentsChanged =
            details.Idnp.Trim() != Idnp ||
            details.DateOfBirth != DateOfBirth ||
            details.LicenseNumber.Trim().ToUpperInvariant() != LicenseNumber ||
            NormalizeCategory(details.LicenseCategory) != LicenseCategory ||
            details.LicenseIssuedOn != LicenseIssuedOn;

        Apply(details);

        if (documentsChanged)
        {
            VerificationStatus = VerificationStatus.Pending;
            VerificationNote = null;
            VerifiedBy = null;
            VerifiedAt = null;
        }
    }

    internal void SetVerification(VerificationStatus status, Guid verifiedBy, string? note, DateTime utcNow)
    {
        VerificationStatus = status;
        VerificationNote = note;
        VerifiedBy = verifiedBy;
        VerifiedAt = utcNow;
    }

    internal void AddToBlacklist(string reason, Guid by, DateTime utcNow)
    {
        IsBlacklisted = true;
        BlacklistReason = reason;
        BlacklistedBy = by;
        BlacklistedAt = utcNow;
    }

    internal void RemoveFromBlacklist()
    {
        IsBlacklisted = false;
        BlacklistReason = null;
        BlacklistedBy = null;
        BlacklistedAt = null;
    }

    /// <summary>Erasure: identity and licence data replaced (the IDNP keeps its unique index with a tag that is not a real IDNP).</summary>
    internal void Anonymize(string tag)
    {
        Phone = "-";
        Idnp = ("X" + tag)[..13].PadRight(13, '0');
        DateOfBirth = new DateOnly(1900, 1, 1);
        LicenseNumber = "-";
        LicenseCategory = "-";
        LicenseIssuedOn = new DateOnly(1900, 1, 1);
        VerificationNote = null;
        BlacklistReason = IsBlacklisted ? "(anonimizat)" : null;
    }

    private void Apply(ClientProfileDetails details)
    {
        Phone = details.Phone.Trim();
        Idnp = details.Idnp.Trim();
        DateOfBirth = details.DateOfBirth;
        LicenseNumber = details.LicenseNumber.Trim().ToUpperInvariant();
        LicenseCategory = NormalizeCategory(details.LicenseCategory);
        LicenseIssuedOn = details.LicenseIssuedOn;
    }

    private static string NormalizeCategory(string category) =>
        string.Join(',', category.ToUpperInvariant().Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Order());

    private static int FullYearsBetween(DateOnly from, DateOnly to)
    {
        var years = to.Year - from.Year;
        return from.AddYears(years) > to ? years - 1 : years;
    }
}
