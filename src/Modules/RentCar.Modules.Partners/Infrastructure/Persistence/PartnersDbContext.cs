using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Partners.Infrastructure.Persistence;

/// <summary>Partners module DbContext. Owns the "partners" schema only.</summary>
public sealed class PartnersDbContext(
    DbContextOptions<PartnersDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "partners";

    public DbSet<Partner> Partners => Set<Partner>();

    public DbSet<Location> Locations => Set<Location>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PartnersDbContext).Assembly);
    }
}
