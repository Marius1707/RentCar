using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Fleet.Infrastructure.Persistence;

/// <summary>Fleet module DbContext. Owns the "fleet" schema only.</summary>
public sealed class FleetDbContext(
    DbContextOptions<FleetDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "fleet";

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<VehicleDocument> VehicleDocuments => Set<VehicleDocument>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FleetDbContext).Assembly);
    }
}
