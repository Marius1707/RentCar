using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RentCar.Modules.Payments.Application;
using RentCar.Modules.Payments.Application.Gateways;
using RentCar.Modules.Payments.Application.Invoicing;
using RentCar.Modules.Payments.Application.Methods;
using RentCar.Modules.Payments.Domain.Invoicing;
using RentCar.Modules.Payments.Infrastructure;
using RentCar.Modules.Payments.Infrastructure.Gateways.Maib;
using RentCar.Modules.Payments.Infrastructure.Gateways.Stripe;
using RentCar.Modules.Payments.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Events;
using RentCar.Shared.Modules;
using RentCar.Shared.Outbox;

namespace RentCar.Modules.Payments;

public sealed class PaymentsModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Payments";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddOutbox<PaymentsDbContext>();
        services.AddDbContext<PaymentsDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", PaymentsDbContext.Schema)));
        services.AddScoped<IPaymentsRepository, PaymentsRepository>();
        services.AddOptions<PaymentsOptions>().Bind(configuration.GetSection(PaymentsOptions.SectionName));

        // ---- ADAPTER: simulated gateways; the active one comes from Payments:Gateway ----
        services.AddScoped<FakeMaibEcommClient>();
        services.AddScoped<FakeStripeClient>();
        services.AddScoped<FakeMaibGatewayAdapter>();
        services.AddScoped<FakeStripeGatewayAdapter>();
        services.AddScoped<IPaymentGateway>(sp =>
            sp.GetRequiredService<IOptions<PaymentsOptions>>().Value.Gateway.Equals("Stripe", StringComparison.OrdinalIgnoreCase)
                ? sp.GetRequiredService<FakeStripeGatewayAdapter>()
                : sp.GetRequiredService<FakeMaibGatewayAdapter>());

        // ---- ABSTRACT FACTORY: one family per payment method ----
        services.AddScoped<IPaymentMethodFactory, CardPaymentFactory>();
        services.AddScoped<IPaymentMethodFactory, CashPaymentFactory>();
        services.AddScoped<IPaymentMethodFactory, BankTransferPaymentFactory>();
        services.AddScoped<PaymentMethodFactoryProvider>();

        // The real IPaymentService — the only line that replaced the stub.
        services.AddScoped<IPaymentService, PaymentService>();

        // ---- BUILDER: invoices ----
        services.AddScoped<InvoiceDirector>();
        services.AddScoped<InvoiceNumberGenerator>();
        services.AddScoped<InvoiceIssuer>();
        services.AddScoped<IInvoicePdfRenderer, QuestPdfInvoiceRenderer>();
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        // Booking → Payments (through Booking's outbox)
        services.AddScoped<BillingEventsHandler>();
        services.AddScoped<IDomainEventHandler<BookingRentalCompletedIntegrationEvent>>(sp => sp.GetRequiredService<BillingEventsHandler>());
        services.AddScoped<IDomainEventHandler<BookingPenaltyChargedIntegrationEvent>>(sp => sp.GetRequiredService<BillingEventsHandler>());
        services.AddScoped<IDomainEventHandler<LateDamageChargeApprovedIntegrationEvent>>(sp => sp.GetRequiredService<BillingEventsHandler>()); // from Inspections
        services.AddScoped<IRevenueDirectory, RevenueDirectory>(); // read by Maintenance (cost / revenue)
        services.AddScoped<IPaymentReportingSource, PaymentReportingSource>(); // Reporting: rebuild of the read model
        services.AddScoped<IPersonalDataExporter, PaymentsPersonalDataExporter>(); // GDPR export
        services.AddScoped<IDomainEventHandler<CustomerErasedIntegrationEvent>, CustomerErasedPaymentsHandler>(); // GDPR erasure (Identity)
        services.AddHostedService<MonthlyB2BInvoicingBackgroundService>();

        // ---- API services (operator side behind the multi-tenant PROXY) ----
        services.AddScoped<IPaymentQueryService, PaymentQueryService>();
        services.AddScoped<PaymentOperatorService>();
        services.AddScoped<IPaymentOperatorService>(sp => new TenantPaymentOperatorServiceProxy(
            sp.GetRequiredService<PaymentOperatorService>(), sp.GetRequiredService<ICurrentUser>()));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}

public static class PaymentsModuleExtensions
{
    public static IServiceCollection AddPaymentsModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<PaymentsModule>(configuration);
}
