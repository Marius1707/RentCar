using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Partners.Application;
using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Modules.Partners.Infrastructure.Persistence;

namespace RentCar.Modules.Partners.Infrastructure;

internal sealed class PublicPartnerCatalog(PartnersDbContext dbContext) : IPublicPartnerCatalog
{
    public async Task<IReadOnlyList<PublicLocationDto>> ListLocationsAsync(CancellationToken cancellationToken = default)
    {
        var partners = await dbContext.Partners.AsNoTracking()
            .Include(p => p.Locations)
            .Where(p => p.Status == PartnerStatus.Active)
            .ToListAsync(cancellationToken);

        return partners
            .SelectMany(p => p.Locations.Where(l => l.IsActive).Select(l => new PublicLocationDto(
                l.Id, p.Id, p.Name, l.Name, l.Address, l.City, l.Country, l.Phone, l.Latitude, l.Longitude,
                l.OpeningHours.Select(s => new DailyScheduleDto(s.Day, s.Opens, s.Closes)).ToList())))
            .OrderBy(l => l.City).ThenBy(l => l.PartnerName).ThenBy(l => l.Name)
            .ToList();
    }
}
