using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain.Creation;
using RentCar.Modules.Inspections.Infrastructure;
using RentCar.Modules.Inspections.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Events;
using RentCar.Shared.Modules;
using RentCar.Shared.Outbox;

namespace RentCar.Modules.Inspections;

public sealed class InspectionsModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Inspections";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddOutbox<InspectionsDbContext>(); // VehicleInspected → Fleet
        services.AddDbContext<InspectionsDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", InspectionsDbContext.Schema)));
        services.AddScoped<IInspectionsRepository, InspectionsRepository>();
        services.AddOptions<InspectionsOptions>().Bind(configuration.GetSection(InspectionsOptions.SectionName));

        // ---- FACTORY METHOD: one creator per kind of inspection ----
        services.AddScoped<InspectionCreator, PickupInspectionCreator>();
        services.AddScoped<InspectionCreator, ReturnInspectionCreator>();
        services.AddScoped<InspectionCreator, MaintenanceInspectionCreator>();
        services.AddScoped<InspectionCreatorProvider>();

        // Composite tree + VISITORS are domain objects created per use; the rate card feeds the cost visitor.
        services.AddScoped<DamageRateCardProvider>();
        services.AddScoped<InspectionWorkflow>();
        services.AddScoped<DamageCaseService>();
        services.AddScoped<InspectionConfirmationService>(); // client confirmation through IDocumentSigningService (Contracts)
        services.AddScoped<InspectionReportService>();
        services.AddScoped<InspectionAgendaService>(); // the mechanic's day
        services.AddScoped<IInspectionPdfRenderer, QuestPdfInspectionRenderer>();
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        // The real IInspectionService (replaces the stub) — used by Booking's RentalFacade.
        services.AddScoped<IInspectionService, InspectionService>();

        // Quality check of Maintenance's work orders (MaintenanceInspectionCreator behind a Shared interface).
        services.AddScoped<IMaintenanceInspectionService, MaintenanceInspectionService>();
        services.AddScoped<IDamageReportingSource, DamageReportingSource>(); // Reporting: rebuild of the read model
        services.AddScoped<IPersonalDataExporter, InspectionsPersonalDataExporter>(); // GDPR export

        // Booking closed → damage cases settled (through Booking's outbox)
        services.AddScoped<IDomainEventHandler<BookingRentalCompletedIntegrationEvent>, BookingCompletedHandler>();

        // ---- API behind the multi-tenant PROXY ----
        services.AddScoped<InspectionApi>();
        services.AddScoped<IInspectionApi>(sp => new TenantInspectionApiProxy(sp.GetRequiredService<InspectionApi>(), sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<IValidator<CreateInspectionRequest>, CreateInspectionRequestValidator>();
        services.AddScoped<IValidator<ReadingsRequest>, ReadingsRequestValidator>();
        services.AddScoped<IValidator<ChecklistRequest>, ChecklistRequestValidator>();
        services.AddScoped<IValidator<AddDamageRequest>, AddDamageRequestValidator>();
        services.AddScoped<IValidator<PhotoRequest>, PhotoRequestValidator>();
        services.AddScoped<IValidator<ConfirmationOtpRequest>, ConfirmationOtpRequestValidator>();
        services.AddScoped<IValidator<ConfirmWithOtpRequest>, ConfirmWithOtpRequestValidator>();
        services.AddScoped<IValidator<ConfirmHandwrittenRequest>, ConfirmHandwrittenRequestValidator>();
        services.AddScoped<IValidator<EstimateRequest>, EstimateRequestValidator>();
        services.AddScoped<IValidator<ApproveRequest>, ApproveRequestValidator>();
        services.AddScoped<IValidator<WaiveRequest>, WaiveRequestValidator>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Controllers are mapped by the host via MapControllers().
    }
}

public static class InspectionsModuleExtensions
{
    public static IServiceCollection AddInspectionsModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<InspectionsModule>(configuration);
}
