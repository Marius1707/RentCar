using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Partners.Infrastructure.Persistence;
using RentCar.Shared.Contracts;

namespace RentCar.Modules.Partners.Infrastructure;

/// <summary>Implements the Shared <see cref="IPartnerDirectory"/> contract for other modules.</summary>
internal sealed class PartnerDirectory(PartnersDbContext dbContext) : IPartnerDirectory
{
    public Task<bool> PartnerExistsAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        dbContext.Partners.AnyAsync(p => p.Id == partnerId, cancellationToken);

    public Task<PartnerInfo?> GetPartnerAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        dbContext.Partners.AsNoTracking()
            .Where(p => p.Id == partnerId)
            .Select(p => new PartnerInfo(p.Id, p.Name, p.Idno, p.ContactEmail, p.ContactPhone, p.Status == Domain.Partners.PartnerStatus.Active))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> LocationBelongsToPartnerAsync(Guid partnerId, Guid locationId, CancellationToken cancellationToken = default) =>
        dbContext.Locations.AnyAsync(l => l.Id == locationId && l.PartnerId == partnerId, cancellationToken);

    public Task<LocationInfo?> GetLocationAsync(Guid locationId, CancellationToken cancellationToken = default) =>
        dbContext.Locations.AsNoTracking()
            .Where(l => l.Id == locationId)
            .Select(l => new LocationInfo(l.Id, l.PartnerId, l.Name, l.Address, l.City, l.Country, l.Phone))
            .FirstOrDefaultAsync(cancellationToken);
}
