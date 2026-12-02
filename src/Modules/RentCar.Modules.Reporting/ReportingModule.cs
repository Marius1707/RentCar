using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RentCar.Modules.Reporting.Application;
using RentCar.Modules.Reporting.Application.Dashboard;
using RentCar.Modules.Reporting.Application.Projections;
using RentCar.Modules.Reporting.Application.Reports;
using RentCar.Modules.Reporting.Infrastructure;
using RentCar.Modules.Reporting.Infrastructure.Export;
using RentCar.Modules.Reporting.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Events;
using RentCar.Shared.Modules;

namespace RentCar.Modules.Reporting;

public sealed class ReportingModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Reporting";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        services.AddDbContext<ReportingDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ReportingDbContext.Schema)));
        services.AddScoped<IReportingStore, ReportingStore>();
        services.AddOptions<ReportingOptions>().Bind(configuration.GetSection(ReportingOptions.SectionName));
        services.AddMemoryCache();

        // ---- Read model: projections of the other modules' integration events (idempotent) + rebuild ----
        services.AddSingleton<IReportCacheInvalidator, ReportCacheGenerations>(); // one version table per application (DI lifetime, not a Singleton class)
        services.AddScoped<ReportingProjector>();
        AddProjection<BookingStatusChangedIntegrationEvent>(services);
        AddProjection<BookingConfirmedIntegrationEvent>(services);
        AddProjection<BookingRentalCompletedIntegrationEvent>(services);
        AddProjection<BookingPenaltyChargedIntegrationEvent>(services);
        AddProjection<BookingExtendedIntegrationEvent>(services);
        AddProjection<BookingVehicleChangedIntegrationEvent>(services);
        AddProjection<VehicleDetailsChangedIntegrationEvent>(services);
        AddProjection<VehicleStatusChangedIntegrationEvent>(services);
        AddProjection<VehicleDocumentAddedIntegrationEvent>(services);
        AddProjection<PaymentSettledIntegrationEvent>(services);
        AddProjection<RefundSettledIntegrationEvent>(services);
        AddProjection<DepositReleasedIntegrationEvent>(services);
        AddProjection<InvoiceIssuedIntegrationEvent>(services);
        AddProjection<DamageCaseOpenedIntegrationEvent>(services);
        AddProjection<DamageCaseEstimatedIntegrationEvent>(services);
        AddProjection<DamageCaseApprovedIntegrationEvent>(services);
        AddProjection<DamageCaseClosedIntegrationEvent>(services);
        AddProjection<WorkOrderClosedIntegrationEvent>(services);
        services.AddScoped<ProjectionRebuilder>();

        // ---- BRIDGE: reports (abstraction) × exporters (implementors); TEMPLATE METHOD in ReportGenerator ----
        services.AddScoped<IReportExporter, JsonReportExporter>();
        services.AddScoped<IReportExporter, PdfReportExporter>();
        services.AddScoped<IReportExporter, ExcelReportExporter>();
        services.AddScoped<IReportExporter, CsvReportExporter>();
        services.AddScoped<IValidator<ReportParameters>, ReportParametersValidator>();
        services.AddScoped<IReportLabels, ReportLabels>();
        services.AddScoped<ReportContext>();
        services.AddScoped<IReportFactory, ReportFactory>();

        // ---- PROXY with cache over the dashboard ----
        services.AddScoped<DashboardService>();
        services.AddScoped<IDashboardService, CachingReportProxy>(sp => ActivatorUtilities.CreateInstance<CachingReportProxy>(sp, sp.GetRequiredService<DashboardService>()));

        // ---- Scheduled weekly report (e-mail with PDF through Notifications) ----
        services.AddScoped<WeeklyReportService>();
        services.AddHostedService<ReportingBackgroundService>();

        // ---- API behind the multi-tenant PROXY ----
        services.AddScoped<ReportingApi>();
        services.AddScoped<IReportingApi>(sp => new TenantReportingApiProxy(sp.GetRequiredService<ReportingApi>(), sp.GetRequiredService<ICurrentUser>()));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Controllers are mapped by the host via MapControllers().
    }

    private static void AddProjection<TEvent>(IServiceCollection services) where TEvent : IIntegrationEvent =>
        services.AddScoped<IDomainEventHandler<TEvent>>(sp => (IDomainEventHandler<TEvent>)(object)sp.GetRequiredService<ReportingProjector>());
}

public static class ReportingModuleExtensions
{
    public static IServiceCollection AddReportingModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<ReportingModule>(configuration);
}
