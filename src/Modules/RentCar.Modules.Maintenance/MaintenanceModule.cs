using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RentCar.Modules.Maintenance.Application;
using RentCar.Modules.Maintenance.Application.Mediation;
using RentCar.Modules.Maintenance.Application.Processes;
using RentCar.Modules.Maintenance.Infrastructure;
using RentCar.Modules.Maintenance.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Events;
using RentCar.Shared.Modules;
using RentCar.Shared.Outbox;

namespace RentCar.Modules.Maintenance;

public sealed class MaintenanceModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Maintenance";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddOutbox<MaintenanceDbContext>(); // VehicleServiceStarted / Ended → Fleet
        services.AddDbContext<MaintenanceDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", MaintenanceDbContext.Schema)));
        services.AddScoped<IMaintenanceRepository, MaintenanceRepository>();
        services.AddOptions<MaintenanceOptions>().Bind(configuration.GetSection(MaintenanceOptions.SectionName));

        // ---- MEDIATOR: the colleagues only know the mediator ----
        services.AddScoped<FleetAvailabilityColleague>();
        services.AddScoped<BookingsColleague>();
        services.AddScoped<ClientNotificationColleague>();
        services.AddScoped<IMaintenanceMediator, MaintenanceMediator>();

        // ---- TEMPLATE METHOD: one process per kind of work order ----
        services.AddScoped<WorkOrderProcessServices>();
        services.AddScoped<WorkOrderProcess, ScheduledServiceWorkOrder>();
        services.AddScoped<WorkOrderProcess, RepairWorkOrder>();
        services.AddScoped<WorkOrderProcess, TireChangeWorkOrder>();
        services.AddScoped<WorkOrderProcess, DamageRepairWorkOrder>();
        services.AddScoped<WorkOrderProcessProvider>();

        services.AddScoped<PlanService>();
        services.AddScoped<WorkOrderService>();
        services.AddScoped<WorkshopService>();
        services.AddScoped<CostService>();
        services.AddScoped<AlertService>();
        services.AddScoped<IMaintenanceReportingSource, MaintenanceReportingSource>(); // Reporting: rebuild of the read model
        services.AddHostedService<MaintenanceAlertsBackgroundService>();

        // Inspections → Maintenance (through Inspections' outbox): approved damage case → damage-repair work order
        services.AddScoped<IDomainEventHandler<DamageCaseApprovedIntegrationEvent>, DamageCaseApprovedHandler>();

        // Fleet → Maintenance: a renewed RCA / ITP releases a held car at once
        services.AddScoped<IDomainEventHandler<VehicleDocumentAddedIntegrationEvent>, VehicleDocumentAddedHandler>();

        // The car is back from a rental → work orders waiting at Open go on
        services.AddScoped<VehicleReturnedHandler>();
        services.AddScoped<IDomainEventHandler<VehicleInspectedIntegrationEvent>>(sp => sp.GetRequiredService<VehicleReturnedHandler>());
        services.AddScoped<IDomainEventHandler<BookingRentalCompletedIntegrationEvent>>(sp => sp.GetRequiredService<VehicleReturnedHandler>());

        // ---- API behind the multi-tenant PROXY ----
        services.AddScoped<MaintenanceApi>();
        services.AddScoped<IMaintenanceApi>(sp => new TenantMaintenanceApiProxy(sp.GetRequiredService<MaintenanceApi>(), sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<IValidator<PlanRequest>, PlanRequestValidator>();
        services.AddScoped<IValidator<ServiceRecordRequest>, ServiceRecordRequestValidator>();
        services.AddScoped<IValidator<CreateWorkOrderRequest>, CreateWorkOrderRequestValidator>();
        services.AddScoped<IValidator<AssignmentRequest>, AssignmentRequestValidator>();
        services.AddScoped<IValidator<DiagnosisRequest>, DiagnosisRequestValidator>();
        services.AddScoped<IValidator<PartRequest>, PartRequestValidator>();
        services.AddScoped<IValidator<WorkReportRequest>, WorkReportRequestValidator>();
        services.AddScoped<IValidator<CancelRequest>, CancelRequestValidator>();
        services.AddScoped<IValidator<WorkshopRequest>, WorkshopRequestValidator>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Controllers are mapped by the host via MapControllers().
    }
}

public static class MaintenanceModuleExtensions
{
    public static IServiceCollection AddMaintenanceModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<MaintenanceModule>(configuration);
}
