namespace RentCar.Shared.Contracts;

/// <summary>Public data of a rental company (e.g. the seller on an invoice).</summary>
public sealed record PartnerInfo(Guid Id, string Name, string Idno, string ContactEmail, string ContactPhone, bool IsActive);

/// <summary>
/// Read-only view of the Partners module for other modules. Implemented by Partners and
/// resolved from DI — callers never reference the Partners project.
/// </summary>
public interface IPartnerDirectory
{
    Task<bool> PartnerExistsAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<PartnerInfo?> GetPartnerAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<bool> LocationBelongsToPartnerAsync(Guid partnerId, Guid locationId, CancellationToken cancellationToken = default);

    Task<LocationInfo?> GetLocationAsync(Guid locationId, CancellationToken cancellationToken = default);
}

/// <summary>Public data of a pickup / return location.</summary>
public sealed record LocationInfo(Guid Id, Guid PartnerId, string Name, string Address, string City, string Country, string? Phone);
