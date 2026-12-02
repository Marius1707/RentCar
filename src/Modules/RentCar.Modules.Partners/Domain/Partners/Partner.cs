using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Partners.Domain.Partners;

public enum PartnerStatus
{
    Active,
    Suspended
}

/// <summary>Rental company on the marketplace (spec §1). Owns its locations (branches).</summary>
public sealed class Partner : AggregateRoot
{
    private readonly List<Location> _locations = [];

    private Partner()
    {
        // EF Core
    }

    private Partner(string idno)
    {
        Idno = idno;
        Status = PartnerStatus.Active;
    }

    public string Name { get; private set; } = null!;

    /// <summary>Company fiscal code (IDNO, 13 digits). Immutable.</summary>
    public string Idno { get; private set; } = null!;

    public string ContactEmail { get; private set; } = null!;

    public string ContactPhone { get; private set; } = null!;

    public string? ContactPerson { get; private set; }

    public string? Website { get; private set; }

    public PartnerStatus Status { get; private set; }

    public string? SuspensionReason { get; private set; }

    public IReadOnlyCollection<Location> Locations => _locations.AsReadOnly();

    public static Partner Register(
        string name,
        string idno,
        string contactEmail,
        string contactPhone,
        string? contactPerson,
        string? website)
    {
        var partner = new Partner(idno.Trim());
        partner.UpdateDetails(name, contactEmail, contactPhone, contactPerson, website);
        return partner;
    }

    public void UpdateDetails(string name, string contactEmail, string contactPhone, string? contactPerson, string? website)
    {
        Name = name.Trim();
        ContactEmail = contactEmail.Trim().ToLowerInvariant();
        ContactPhone = contactPhone.Trim();
        ContactPerson = string.IsNullOrWhiteSpace(contactPerson) ? null : contactPerson.Trim();
        Website = string.IsNullOrWhiteSpace(website) ? null : website.Trim();
    }

    public Result Suspend(string reason)
    {
        if (Status == PartnerStatus.Suspended)
        {
            return PartnerErrors.AlreadySuspended;
        }

        Status = PartnerStatus.Suspended;
        SuspensionReason = reason.Trim();
        return Result.Success();
    }

    public Result Activate()
    {
        if (Status == PartnerStatus.Active)
        {
            return PartnerErrors.AlreadyActive;
        }

        Status = PartnerStatus.Active;
        SuspensionReason = null;
        return Result.Success();
    }

    public Result<Location> AddLocation(LocationDetails details)
    {
        if (Status == PartnerStatus.Suspended)
        {
            return PartnerErrors.PartnerSuspended;
        }

        var location = new Location(Id, details);
        _locations.Add(location);
        return location;
    }

    public Result<Location> UpdateLocation(Guid locationId, LocationDetails details)
    {
        var location = FindLocation(locationId);
        if (location is null)
        {
            return PartnerErrors.LocationNotFound(locationId);
        }

        location.Update(details);
        return location;
    }

    public Result RemoveLocation(Guid locationId)
    {
        var location = FindLocation(locationId);
        if (location is null)
        {
            return PartnerErrors.LocationNotFound(locationId);
        }

        _locations.Remove(location);
        return Result.Success();
    }

    public Location? FindLocation(Guid locationId) => _locations.FirstOrDefault(l => l.Id == locationId);
}
