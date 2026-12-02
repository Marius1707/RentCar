using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RentCar.Shared.Auth;
using RentCar.Shared.Events;
using RentCar.Shared.Files;
using RentCar.Shared.Health;
using RentCar.Shared.Jobs;
using RentCar.Shared.Outbox;
using RentCar.Shared.Time;

namespace RentCar.Shared.Modules;

public static class ModuleExtensions
{
    /// <summary>Registers the building blocks every module relies on.</summary>
    public static IServiceCollection AddSharedKernel(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.AddHttpContextAccessor();
        services.TryAddScoped<ICurrentUser, HttpContextCurrentUser>();
        services.TryAdd(ServiceDescriptor.Singleton(TimeProvider.System));

        services.AddOptions<ClockOptions>().Bind(configuration.GetSection(ClockOptions.SectionName));
        services.TryAddSingleton<IClock, SystemClock>();

        services.AddOptions<FileStorageOptions>().Bind(configuration.GetSection(FileStorageOptions.SectionName));
        services.TryAddSingleton<IFileStorage, LocalDiskFileStorage>();

        services.AddOptions<OutboxOptions>().Bind(configuration.GetSection(OutboxOptions.SectionName));

        // Health: every outbox and every background job (the host adds the database check and maps /health).
        services.TryAddSingleton<IJobMonitor, JobMonitor>();
        services.AddHealthChecks()
            .AddCheck<OutboxHealthCheck>("outbox", tags: ["ready"])
            .AddCheck<JobsHealthCheck>("jobs", tags: ["ready"]);
        return services;
    }

    /// <summary>
    /// Registers a module: its services, its controllers (as an MVC application part) and the module
    /// itself, so the host can map its endpoints later.
    /// </summary>
    public static IServiceCollection AddModule<TModule>(this IServiceCollection services, IConfiguration configuration)
        where TModule : class, IModule, new()
    {
        var module = new TModule();
        module.RegisterServices(services, configuration);

        services.AddControllers().AddApplicationPart(typeof(TModule).Assembly);
        services.TryAddEnumerable(ServiceDescriptor.Transient<IModule, TModule>());

        return services;
    }

    /// <summary>Maps the endpoints of every registered module.</summary>
    public static IEndpointRouteBuilder MapModules(this IEndpointRouteBuilder endpoints)
    {
        foreach (var module in endpoints.ServiceProvider.GetServices<IModule>())
        {
            module.MapEndpoints(endpoints);
        }

        return endpoints;
    }
}
