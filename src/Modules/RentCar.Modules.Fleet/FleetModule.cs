using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RentCar.Modules.Fleet.Application.Vehicles;
using RentCar.Modules.Fleet.Application.Vehicles.EventHandlers;
using RentCar.Modules.Fleet.Domain.Vehicles.Events;
using RentCar.Modules.Fleet.Infrastructure;
using RentCar.Modules.Fleet.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Contracts;
using RentCar.Shared.Events;
using RentCar.Shared.Modules;
using RentCar.Shared.Outbox;

namespace RentCar.Modules.Fleet;

public sealed class FleetModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Fleet";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddOutbox<FleetDbContext>(); // delivers this module's integration events
        services.AddDbContext<FleetDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FleetDbContext.Schema)));

        // Infrastructure
        services.AddScoped<IVehicleRepository, VehicleRepository>();

        // Application
        // Proxy: controllers get IVehicleService = TenantVehicleServiceProxy(VehicleService, ICurrentUser).
        services.AddScoped<VehicleService>();
        services.AddScoped<IVehicleService>(sp => new TenantVehicleServiceProxy(
            sp.GetRequiredService<VehicleService>(),
            sp.GetRequiredService<ICurrentUser>()));
        services.AddScoped<IValidator<RegisterVehicleRequest>, RegisterVehicleRequestValidator>();
        services.AddScoped<IValidator<UpdateVehicleRequest>, UpdateVehicleRequestValidator>();
        services.AddScoped<IValidator<ChangeVehicleStatusRequest>, ChangeVehicleStatusRequestValidator>();
        services.AddScoped<IValidator<AddVehicleDocumentRequest>, AddVehicleDocumentRequestValidator>();
        services.AddScoped<IValidator<VehicleSearchQuery>, VehicleSearchQueryValidator>();

        // Public contract for other modules (not tenant-filtered).
        services.AddScoped<IFleetDirectory, FleetDirectory>();
        services.AddScoped<IFleetReportingSource, FleetReportingSource>(); // Reporting: rebuild of the read model

        // Domain event handlers
        services.AddScoped<IDomainEventHandler<VehicleStatusChangedDomainEvent>, LogVehicleStatusChangedHandler>();

        // Reactions to Booking (integration events defined in Shared).
        services.AddScoped<BookingEventsHandler>();
        services.AddScoped<IDomainEventHandler<BookingVehicleReservedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
        services.AddScoped<IDomainEventHandler<BookingVehicleReleasedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
        services.AddScoped<IDomainEventHandler<BookingRentalStartedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
        services.AddScoped<IDomainEventHandler<BookingRentalCompletedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
        services.AddScoped<IDomainEventHandler<VehicleInspectedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>()); // from Inspections
        services.AddScoped<IDomainEventHandler<VehicleServiceStartedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>()); // from Maintenance
        services.AddScoped<IDomainEventHandler<VehicleServiceEndedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Fleet exposes MVC controllers (FleetController), mapped by the host's MapControllers().
    }
}

public static class FleetModuleExtensions
{
    /// <summary>Registers the Fleet module: DbContext ("fleet" schema), repository, services, validators, controllers.</summary>
    public static IServiceCollection AddFleetModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<FleetModule>(configuration);
}
