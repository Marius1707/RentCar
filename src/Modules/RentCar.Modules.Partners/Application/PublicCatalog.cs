namespace RentCar.Modules.Partners.Application;

/// <summary>A pickup / return location as shown to anyone searching for a car (active companies only).</summary>
public sealed record PublicLocationDto(
    Guid Id,
    Guid PartnerId,
    string PartnerName,
    string Name,
    string Address,
    string City,
    string Country,
    string? Phone,
    double? Latitude,
    double? Longitude,
    IReadOnlyList<DailyScheduleDto> OpeningHours);

/// <summary>Public, read-only catalogue of the marketplace (no tenant data: no contacts, IDNO or inactive branches).</summary>
public interface IPublicPartnerCatalog
{
    /// <summary>Active locations of active companies, by city and name.</summary>
    Task<IReadOnlyList<PublicLocationDto>> ListLocationsAsync(CancellationToken cancellationToken = default);
}
