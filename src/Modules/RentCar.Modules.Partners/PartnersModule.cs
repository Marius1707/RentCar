using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RentCar.Modules.Partners.Application;
using RentCar.Modules.Partners.Infrastructure;
using RentCar.Modules.Partners.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Contracts;
using RentCar.Shared.Modules;
using RentCar.Shared.Outbox;

namespace RentCar.Modules.Partners;

public sealed class PartnersModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Partners";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddOutbox<PartnersDbContext>(); // delivers this module's integration events
        services.AddDbContext<PartnersDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", PartnersDbContext.Schema)));

        services.AddScoped<IPartnerRepository, PartnerRepository>();

        // Proxy: controllers get IPartnerService = TenantPartnerServiceProxy(PartnerService, ICurrentUser).
        services.AddScoped<PartnerService>();
        services.AddScoped<IPartnerService>(sp => new TenantPartnerServiceProxy(
            sp.GetRequiredService<PartnerService>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<IValidator<CreatePartnerRequest>, CreatePartnerRequestValidator>();
        services.AddScoped<IValidator<UpdatePartnerRequest>, UpdatePartnerRequestValidator>();
        services.AddScoped<IValidator<SuspendPartnerRequest>, SuspendPartnerRequestValidator>();
        services.AddScoped<IValidator<LocationRequest>, LocationRequestValidator>();
        services.AddScoped<IValidator<PartnerListQuery>, PartnerListQueryValidator>();

        // Public contract for other modules.
        services.AddScoped<IPartnerDirectory, PartnerDirectory>();

        // Public catalogue (anonymous search page).
        services.AddScoped<IPublicPartnerCatalog, PublicPartnerCatalog>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Controllers are mapped by the host via MapControllers().
    }
}

public static class PartnersModuleExtensions
{
    public static IServiceCollection AddPartnersModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<PartnersModule>(configuration);
}
