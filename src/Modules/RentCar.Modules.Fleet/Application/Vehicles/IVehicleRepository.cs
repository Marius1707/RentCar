using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Application.Vehicles;

/// <summary>Persistence port for the Vehicle aggregate. Implemented in Infrastructure.</summary>
public interface IVehicleRepository
{
    Task<Vehicle?> GetByIdAsync(Guid id, bool includeDocuments, CancellationToken cancellationToken = default);

    Task<bool> VinExistsAsync(string vin, CancellationToken cancellationToken = default);

    Task<bool> RegistrationNumberExistsAsync(string registrationNumber, Guid? excludeVehicleId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Vehicle> Items, int TotalCount)> SearchAsync(VehicleSearchQuery query, CancellationToken cancellationToken = default);

    /// <summary>Vehicles in use (not decommissioned) with their documents, for one company or all.</summary>
    Task<IReadOnlyList<Vehicle>> ListWithDocumentsAsync(Guid? partnerId, CancellationToken cancellationToken = default);

    void Add(Vehicle vehicle);

    void Remove(Vehicle vehicle);

    /// <summary>Commits the unit of work. Concurrency / uniqueness violations come back as failures.</summary>
    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}
