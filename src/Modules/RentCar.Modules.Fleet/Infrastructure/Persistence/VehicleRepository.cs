using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Fleet.Application.Vehicles;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Infrastructure.Persistence;

internal sealed class VehicleRepository(FleetDbContext dbContext) : IVehicleRepository
{
    public Task<Vehicle?> GetByIdAsync(Guid id, bool includeDocuments, CancellationToken cancellationToken = default)
    {
        IQueryable<Vehicle> query = dbContext.Vehicles;
        if (includeDocuments)
        {
            query = query.Include(v => v.Documents);
        }

        return query.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<Vehicle>> ListWithDocumentsAsync(Guid? partnerId, CancellationToken cancellationToken = default) =>
        await dbContext.Vehicles.AsNoTracking().Include(v => v.Documents)
            .Where(v => v.Status != VehicleStatus.Decommissioned && (partnerId == null || v.PartnerId == partnerId))
            .ToListAsync(cancellationToken);

    public Task<bool> VinExistsAsync(string vin, CancellationToken cancellationToken = default) =>
        dbContext.Vehicles.AnyAsync(v => v.Vin == vin, cancellationToken);

    public Task<bool> RegistrationNumberExistsAsync(string registrationNumber, Guid? excludeVehicleId, CancellationToken cancellationToken = default) =>
        dbContext.Vehicles.AnyAsync(
            v => v.RegistrationNumber == registrationNumber && (excludeVehicleId == null || v.Id != excludeVehicleId),
            cancellationToken);

    public async Task<(IReadOnlyList<Vehicle> Items, int TotalCount)> SearchAsync(VehicleSearchQuery query, CancellationToken cancellationToken = default)
    {
        var vehicles = dbContext.Vehicles.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = $"%{query.Text.Trim()}%";
            vehicles = vehicles.Where(v =>
                EF.Functions.ILike(v.Vin, pattern) ||
                EF.Functions.ILike(v.RegistrationNumber, pattern) ||
                EF.Functions.ILike(v.Make, pattern) ||
                EF.Functions.ILike(v.Model, pattern));
        }

        if (query.PartnerId is { } partnerId) vehicles = vehicles.Where(v => v.PartnerId == partnerId);
        if (query.LocationId is { } locationId) vehicles = vehicles.Where(v => v.CurrentLocationId == locationId);
        if (query.Status is { } status) vehicles = vehicles.Where(v => v.Status == status);
        if (query.Class is { } vehicleClass) vehicles = vehicles.Where(v => v.Class == vehicleClass);
        if (query.FuelType is { } fuelType) vehicles = vehicles.Where(v => v.FuelType == fuelType);
        if (query.Transmission is { } transmission) vehicles = vehicles.Where(v => v.Transmission == transmission);
        if (query.MinSeats is { } minSeats) vehicles = vehicles.Where(v => v.Seats >= minSeats);
        if (query.YearFrom is { } yearFrom) vehicles = vehicles.Where(v => v.Year >= yearFrom);
        if (query.YearTo is { } yearTo) vehicles = vehicles.Where(v => v.Year <= yearTo);

        foreach (var feature in query.Features ?? [])
        {
            vehicles = vehicles.Where(v => v.Features.Contains(feature));
        }

        var total = await vehicles.CountAsync(cancellationToken);
        var items = await vehicles
            .OrderBy(v => v.Make).ThenBy(v => v.Model).ThenBy(v => v.RegistrationNumber)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public void Add(Vehicle vehicle) => dbContext.Vehicles.Add(vehicle);

    public void Remove(Vehicle vehicle) => dbContext.Vehicles.Remove(vehicle);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return VehicleErrors.ConcurrencyConflict;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            return Error.Conflict("Fleet.Vehicle.Duplicate", $"A vehicle with the same unique value already exists ({pg.ConstraintName}).");
        }
    }
}
