using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace RentCar.Shared.Modules;

/// <summary>
/// Entry point of a module. The host calls <see cref="RegisterServices"/> while building the
/// container and <see cref="MapEndpoints"/> after the app is built.
/// </summary>
public interface IModule
{
    string Name { get; }

    void RegisterServices(IServiceCollection services, IConfiguration configuration);

    /// <summary>Maps minimal-API endpoints. Controllers are mapped by the host via MapControllers.</summary>
    void MapEndpoints(IEndpointRouteBuilder endpoints);
}
