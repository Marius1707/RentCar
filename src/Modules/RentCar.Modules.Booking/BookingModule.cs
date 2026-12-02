using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Application.Commands;
using RentCar.Modules.Bookings.Application.Validation;
using RentCar.Modules.Bookings.Infrastructure;
using RentCar.Modules.Bookings.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Modules;
using RentCar.Shared.Outbox;

namespace RentCar.Modules.Bookings;

public sealed class BookingModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Booking";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddOutbox<BookingDbContext>(); // delivers this module's integration events
        services.AddDbContext<BookingDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BookingDbContext.Schema)));

        services.AddScoped<IBookingRepository, BookingRepository>();
        services.AddScoped<IBookingDirectory, BookingDirectory>(); // read by Inspections (customer, extras, pickup readings) and Maintenance (revenue)
        services.AddScoped<IVehicleBookingsReassigner, VehicleBookingsReassigner>(); // Maintenance mediator: vehicle goes to service
        services.AddScoped<IBookingReportingSource, BookingReportingSource>(); // Reporting: rebuild of the read model
        services.AddScoped<ICustomerBookingActivity, CustomerBookingActivityProvider>(); // Identity: erasure / retention
        services.AddScoped<IPersonalDataExporter, BookingPersonalDataExporter>();     // GDPR export
        services.AddScoped<BookingPolicyProvider>();
        services.AddScoped<AvailabilityService>();

        // ---- CHAIN OF RESPONSIBILITY: the order of the rules is configured here. ----
        // Handlers are transient: each chain links its own instances.
        services.AddTransient<VehicleAvailabilityHandler>();
        services.AddTransient<VehicleDocumentsHandler>();
        services.AddTransient<DriverEligibilityHandler>();
        services.AddTransient<BlacklistHandler>();
        services.AddTransient<CustomerDocumentsApprovedHandler>();
        services.AddTransient<DepositCoverageHandler>();

        // Full chain, used when a booking is created:
        // availability → RCA/ITP → age & licence → blacklist → documents approved → deposit coverable
        services.AddScoped<IBookingValidator>(sp => BookingValidationChain.Link(
            sp.GetRequiredService<VehicleAvailabilityHandler>(),
            sp.GetRequiredService<VehicleDocumentsHandler>(),
            sp.GetRequiredService<DriverEligibilityHandler>(),
            sp.GetRequiredService<BlacklistHandler>(),
            sp.GetRequiredService<CustomerDocumentsApprovedHandler>(),
            sp.GetRequiredService<DepositCoverageHandler>()));

        // Vehicle-only chain, used when an operator reassigns a vehicle: availability → RCA/ITP
        services.AddScoped<IVehicleBookingValidator>(sp => new VehicleBookingValidator(BookingValidationChain.Link(
            sp.GetRequiredService<VehicleAvailabilityHandler>(),
            sp.GetRequiredService<VehicleDocumentsHandler>())));

        // ---- COMMAND ----
        services.AddScoped<BookingCommandDependencies>();
        services.AddScoped<BookingCommandFactory>();
        services.AddScoped<IBookingCommandInvoker, BookingCommandInvoker>();

        // ---- FACADE ----
        services.AddScoped<IRentalFacade, RentalFacade>();

        // ---- Services (operator side behind the multi-tenant PROXY) ----
        services.AddScoped<IClientBookingService, ClientBookingService>();
        services.AddScoped<OperatorBookingService>();
        services.AddScoped<IBookingOperatorService>(sp => new TenantBookingOperatorServiceProxy(
            sp.GetRequiredService<OperatorBookingService>(),
            sp.GetRequiredService<ICurrentUser>()));

        // ---- Background job: 15-minute holds ----
        services.AddScoped<HoldExpirationService>();
        services.AddHostedService<HoldExpirationBackgroundService>();

        services.AddScoped<IValidator<AvailabilityQuery>, AvailabilityQueryValidator>();
        services.AddScoped<IValidator<CreateBookingRequest>, CreateBookingRequestValidator>();
        services.AddScoped<IValidator<RebookRequest>, RebookRequestValidator>();
        services.AddScoped<IValidator<ReasonRequest>, ReasonRequestValidator>();
        services.AddScoped<IValidator<ExtendBookingRequest>, ExtendBookingRequestValidator>();
        services.AddScoped<IValidator<StartRentalRequest>, StartRentalRequestValidator>();
        services.AddScoped<IValidator<FinishRentalRequest>, FinishRentalRequestValidator>();
        services.AddScoped<IValidator<BookingPolicyRequest>, BookingPolicyRequestValidator>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Controllers are mapped by the host via MapControllers().
    }
}

public static class BookingModuleExtensions
{
    public static IServiceCollection AddBookingModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<BookingModule>(configuration);
}
