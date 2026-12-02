using RentCar.Shared.Domain;

namespace RentCar.Modules.Partners.Domain.Partners;

/// <summary>Opening interval for one weekday. Days without an entry are closed.</summary>
public sealed class DailySchedule
{
    private DailySchedule()
    {
        // EF Core
    }

    public DailySchedule(DayOfWeek day, TimeOnly opens, TimeOnly closes)
    {
        Day = day;
        Opens = opens;
        Closes = closes;
    }

    public DayOfWeek Day { get; private set; }

    public TimeOnly Opens { get; private set; }

    public TimeOnly Closes { get; private set; }
}

/// <summary>Input for creating or updating a location.</summary>
public sealed record LocationDetails(
    string Name,
    string Address,
    string City,
    string Country,
    string? Phone,
    double? Latitude,
    double? Longitude,
    IReadOnlyList<DailySchedule> OpeningHours,
    bool IsActive = true);

/// <summary>Branch of a rental company: address, city, opening hours, coordinates.</summary>
public sealed class Location : BaseEntity
{
    private List<DailySchedule> _openingHours = [];

    private Location()
    {
        // EF Core
    }

    internal Location(Guid partnerId, LocationDetails details)
    {
        PartnerId = partnerId;
        Update(details);
    }

    public Guid PartnerId { get; private set; }

    public string Name { get; private set; } = null!;

    public string Address { get; private set; } = null!;

    public string City { get; private set; } = null!;

    /// <summary>ISO 3166-1 alpha-2, e.g. "MD", "RO".</summary>
    public string Country { get; private set; } = null!;

    public string? Phone { get; private set; }

    public double? Latitude { get; private set; }

    public double? Longitude { get; private set; }

    public bool IsActive { get; private set; }

    public IReadOnlyList<DailySchedule> OpeningHours => _openingHours;

    public bool IsOpenAt(DayOfWeek day, TimeOnly time) =>
        IsActive && _openingHours.Any(s => s.Day == day && s.Opens <= time && time < s.Closes);

    internal void Update(LocationDetails details)
    {
        Name = details.Name.Trim();
        Address = details.Address.Trim();
        City = details.City.Trim();
        Country = details.Country.Trim().ToUpperInvariant();
        Phone = string.IsNullOrWhiteSpace(details.Phone) ? null : details.Phone.Trim();
        Latitude = details.Latitude;
        Longitude = details.Longitude;
        IsActive = details.IsActive;
        _openingHours = details.OpeningHours.OrderBy(s => s.Day).ThenBy(s => s.Opens).ToList();
    }
}
