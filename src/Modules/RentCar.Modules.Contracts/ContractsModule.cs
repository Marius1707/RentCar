using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RentCar.Modules.Contracts.Application;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Building;
using RentCar.Modules.Contracts.Infrastructure;
using RentCar.Modules.Contracts.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Events;
using RentCar.Shared.Modules;
using RentCar.Shared.Outbox;

namespace RentCar.Modules.Contracts;

public sealed class ContractsModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Contracts";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddOutbox<ContractsDbContext>();
        services.AddDbContext<ContractsDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ContractsDbContext.Schema)));
        services.AddScoped<IContractsRepository, ContractsRepository>();
        services.AddOptions<ContractsOptions>().Bind(configuration.GetSection(ContractsOptions.SectionName));

        // ---- BUILDER: the director holds the recipes; builders are created per contract / addendum ----
        services.AddScoped<ContractDirector>();
        services.AddScoped<ContractNumberGenerator>();
        services.AddScoped<ContractTemplateProvider>();
        services.AddScoped<ContractGenerator>();

        // ---- MEMENTO: snapshot + addendum on every change ----
        services.AddScoped<ContractAmendmentService>();

        // ---- Signing (OTP via INotificationSender, drawn signature via IFileStorage) and the PDF ----
        services.AddScoped<IOtpCodeGenerator, RandomOtpCodeGenerator>();
        services.AddScoped<ContractSigningService>();
        services.AddScoped<IContractPdfRenderer, QuestPdfContractRenderer>();
        services.AddScoped<ContractDocumentService>();
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        // The real IRentalContractService (replaces the stub) — read by Booking's RentalFacade.
        services.AddScoped<IRentalContractService, RentalContractService>();

        // The signing mechanism for other modules' documents (e.g. inspection reports).
        services.AddScoped<IDocumentSigningService, DocumentSigningService>();
        services.AddScoped<IPersonalDataExporter, RentCar.Modules.Contracts.Infrastructure.ContractsPersonalDataExporter>(); // GDPR export

        // Booking → Contracts (through Booking's outbox)
        services.AddScoped<BookingEventsHandler>();
        services.AddScoped<IDomainEventHandler<BookingConfirmedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
        services.AddScoped<IDomainEventHandler<BookingWithdrawnIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
        services.AddScoped<IDomainEventHandler<BookingRentalStartedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
        services.AddScoped<IDomainEventHandler<BookingRentalCompletedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
        services.AddScoped<IDomainEventHandler<BookingExtendedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());
        services.AddScoped<IDomainEventHandler<BookingVehicleChangedIntegrationEvent>>(sp => sp.GetRequiredService<BookingEventsHandler>());

        // In-module: fully signed → PDF by e-mail
        services.AddScoped<IDomainEventHandler<ContractDocumentSignedDomainEvent>, ContractSignedEmailHandler>();

        // ---- API service behind the multi-tenant PROXY ----
        services.AddScoped<ContractService>();
        services.AddScoped<IContractService>(sp => new TenantContractServiceProxy(
            sp.GetRequiredService<ContractService>(), sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<IValidator<RequestOtpRequest>, RequestOtpRequestValidator>();
        services.AddScoped<IValidator<SignWithOtpRequest>, SignWithOtpRequestValidator>();
        services.AddScoped<IValidator<HandwrittenSignatureRequest>, HandwrittenSignatureRequestValidator>();
        services.AddScoped<IValidator<ContractTemplateRequest>, ContractTemplateRequestValidator>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Controllers are mapped by the host via MapControllers().
    }
}

public static class ContractsModuleExtensions
{
    public static IServiceCollection AddContractsModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<ContractsModule>(configuration);
}
