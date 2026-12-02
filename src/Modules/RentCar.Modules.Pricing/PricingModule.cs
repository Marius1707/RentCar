using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RentCar.Modules.Pricing.Application;
using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Modules.Pricing.Domain.Calculation.Strategies;
using RentCar.Modules.Pricing.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Modules;
using RentCar.Shared.Outbox;

namespace RentCar.Modules.Pricing;

public sealed class PricingModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Pricing";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddOutbox<PricingDbContext>(); // delivers this module's integration events
        services.AddDbContext<PricingDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", PricingDbContext.Schema)));

        services.AddScoped<IPricingRepository, PricingRepository>();

        // Calculation (Strategy + Decorator live in the domain; the resolver is injected).
        services.AddScoped<IPricingStrategyResolver, PricingStrategyResolver>();
        services.AddScoped<QuoteCalculator>();
        services.AddScoped<IPriceQuoteService, PriceQuoteService>();
        services.AddScoped<IPriceQuoteProvider, PriceQuoteProvider>(); // public contract for other modules

        // Configuration CRUD behind the multi-tenant proxy.
        services.AddScoped<PricingAdminService>();
        services.AddScoped<IPricingAdminService>(sp => new TenantPricingAdminServiceProxy(
            sp.GetRequiredService<PricingAdminService>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<IValidator<PriceQuoteRequest>, PriceQuoteRequestValidator>();
        services.AddScoped<IValidator<TariffRequest>, TariffRequestValidator>();
        services.AddScoped<IValidator<PricingPolicyRequest>, PricingPolicyRequestValidator>();
        services.AddScoped<IValidator<SeasonRequest>, SeasonRequestValidator>();
        services.AddScoped<IValidator<PromoCodeRequest>, PromoCodeRequestValidator>();
        services.AddScoped<IValidator<ExtraOptionRequest>, ExtraOptionRequestValidator>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Controllers are mapped by the host via MapControllers().
    }
}

public static class PricingModuleExtensions
{
    public static IServiceCollection AddPricingModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<PricingModule>(configuration);
}
