using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Modules.Partners.Domain.Structure;

namespace RentCar.Modules.Partners.Application;

public sealed record CreatePartnerRequest(
    string Name,
    string Idno,
    string ContactEmail,
    string ContactPhone,
    string? ContactPerson,
    string? Website);

public sealed record UpdatePartnerRequest(
    string Name,
    string ContactEmail,
    string ContactPhone,
    string? ContactPerson,
    string? Website);

public sealed record SuspendPartnerRequest(string Reason);

public sealed record DailyScheduleDto(DayOfWeek Day, TimeOnly Opens, TimeOnly Closes);

public sealed record LocationRequest(
    string Name,
    string Address,
    string City,
    string Country,
    string? Phone,
    double? Latitude,
    double? Longitude,
    IReadOnlyList<DailyScheduleDto>? OpeningHours,
    bool IsActive = true);

public sealed record PartnerListQuery
{
    /// <summary>Matches name or IDNO.</summary>
    public string? Text { get; init; }

    public PartnerStatus? Status { get; init; }

    /// <summary>Restricts the list to one partner (set automatically for Operators/Mechanics).</summary>
    public Guid? PartnerId { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 20;
}

public sealed record LocationDto(
    Guid Id,
    Guid PartnerId,
    string Name,
    string Address,
    string City,
    string Country,
    string? Phone,
    double? Latitude,
    double? Longitude,
    bool IsActive,
    IReadOnlyList<DailyScheduleDto> OpeningHours);

public sealed record PartnerDto(
    Guid Id,
    string Name,
    string Idno,
    string ContactEmail,
    string ContactPhone,
    string? ContactPerson,
    string? Website,
    PartnerStatus Status,
    string? SuspensionReason,
    IReadOnlyList<LocationDto> Locations,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record PartnerListItemDto(Guid Id, string Name, string Idno, PartnerStatus Status, int LocationCount);

/// <summary>A node of the Company → Locations → Vehicles tree, with totals computed on its subtree.</summary>
public sealed record OrganizationNodeDto(
    Guid Id,
    string Name,
    OrganizationNodeKind Kind,
    int VehicleCount,
    int AvailableVehicleCount,
    int SeatCapacity,
    IReadOnlyList<OrganizationNodeDto> Children);

internal static class PartnerMappings
{
    public static PartnerDto ToDto(this Partner p) => new(
        p.Id,
        p.Name,
        p.Idno,
        p.ContactEmail,
        p.ContactPhone,
        p.ContactPerson,
        p.Website,
        p.Status,
        p.SuspensionReason,
        p.Locations.OrderBy(l => l.Name).Select(l => l.ToDto()).ToList(),
        p.CreatedAt,
        p.UpdatedAt);

    public static PartnerListItemDto ToListItem(this Partner p) =>
        new(p.Id, p.Name, p.Idno, p.Status, p.Locations.Count);

    public static LocationDto ToDto(this Location l) => new(
        l.Id,
        l.PartnerId,
        l.Name,
        l.Address,
        l.City,
        l.Country,
        l.Phone,
        l.Latitude,
        l.Longitude,
        l.IsActive,
        l.OpeningHours.Select(s => new DailyScheduleDto(s.Day, s.Opens, s.Closes)).ToList());

    public static LocationDetails ToDetails(this LocationRequest r) => new(
        r.Name,
        r.Address,
        r.City,
        r.Country,
        r.Phone,
        r.Latitude,
        r.Longitude,
        (r.OpeningHours ?? []).Select(s => new DailySchedule(s.Day, s.Opens, s.Closes)).ToList(),
        r.IsActive);

    /// <summary>Same recursive mapping for every node kind — the client of the Composite never branches on type.</summary>
    public static OrganizationNodeDto ToDto(this OrganizationNode node) => new(
        node.Id,
        node.Name,
        node.Kind,
        node.VehicleCount(),
        node.AvailableVehicleCount(),
        node.SeatCapacity(),
        node.Children.Select(c => c.ToDto()).ToList());
}
