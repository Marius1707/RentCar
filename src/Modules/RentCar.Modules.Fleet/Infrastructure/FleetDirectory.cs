using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Modules.Fleet.Infrastructure.Persistence;

namespace RentCar.Modules.Fleet.Infrastructure;

/// <summary>Implements the Shared <see cref="IFleetDirectory"/> contract for other modules.</summary>
internal sealed class FleetDirectory(FleetDbContext dbContext) : IFleetDirectory
{
    private static readonly VehicleStatus[] NonOperational = [VehicleStatus.InService, VehicleStatus.Damaged, VehicleStatus.Decommissioned];

    private static readonly Expression<Func<Vehicle, FleetVehicleInfo>> ToInfoExpression = v => new FleetVehicleInfo(
        v.Id,
        v.PartnerId,
        v.CurrentLocationId,
        v.RegistrationNumber,
        v.Make,
        v.Model,
        v.Class,
        v.Seats,
        v.Status == VehicleStatus.Available,
        v.FuelType,
        v.Transmission,
        v.Features.ToList(),
        v.Status != VehicleStatus.InService && v.Status != VehicleStatus.Damaged && v.Status != VehicleStatus.Decommissioned,
        v.Mileage,
        v.Status.ToString(),
        v.Year,
        v.Color,
        v.Photos.ToList());

    private static readonly Func<Vehicle, FleetVehicleInfo> ToInfo = ToInfoExpression.Compile();

    public Task<FleetVehicleInfo?> GetVehicleAsync(Guid vehicleId, CancellationToken cancellationToken = default) =>
        dbContext.Vehicles
            .AsNoTracking()
            .Where(v => v.Id == vehicleId)
            .Select(ToInfoExpression)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<FleetVehicleInfo>> GetVehiclesByPartnerAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        await dbContext.Vehicles
            .AsNoTracking()
            .Where(v => v.PartnerId == partnerId && v.Status != VehicleStatus.Decommissioned)
            .Select(ToInfoExpression)
            .ToListAsync(cancellationToken);

    public Task<int> CountVehiclesAtLocationAsync(Guid locationId, CancellationToken cancellationToken = default) =>
        dbContext.Vehicles.CountAsync(
            v => v.CurrentLocationId == locationId && v.Status != VehicleStatus.Decommissioned,
            cancellationToken);

    public async Task<IReadOnlyList<FleetVehicleInfo>> SearchVehiclesAsync(FleetVehicleSearch search, CancellationToken cancellationToken = default)
    {
        var vehicles = dbContext.Vehicles.AsNoTracking().Where(v => !NonOperational.Contains(v.Status));

        if (search.LocationId is { } locationId) vehicles = vehicles.Where(v => v.CurrentLocationId == locationId);
        if (search.PartnerId is { } partnerId) vehicles = vehicles.Where(v => v.PartnerId == partnerId);
        if (search.Class is { } vehicleClass) vehicles = vehicles.Where(v => v.Class == vehicleClass);
        if (search.FuelType is { } fuelType) vehicles = vehicles.Where(v => v.FuelType == fuelType);
        if (search.Transmission is { } transmission) vehicles = vehicles.Where(v => v.Transmission == transmission);
        if (search.MinSeats is { } minSeats) vehicles = vehicles.Where(v => v.Seats >= minSeats);
        foreach (var feature in search.Features ?? [])
        {
            vehicles = vehicles.Where(v => v.Features.Contains(feature));
        }

        if (search.DocumentsValidFrom is not { } from || search.DocumentsValidTo is not { } to)
        {
            return await vehicles.OrderBy(v => v.Make).ThenBy(v => v.Model).Select(ToInfoExpression).ToListAsync(cancellationToken);
        }

        // Document coverage is a domain rule; evaluate it on the loaded aggregates.
        var withDocuments = await vehicles.Include(v => v.Documents).OrderBy(v => v.Make).ThenBy(v => v.Model).ToListAsync(cancellationToken);
        return withDocuments
            .Where(v => v.InvalidMandatoryDocumentsDuring(from, to).Count == 0)
            .Select(ToInfo)
            .ToList();
    }

    public async Task<IReadOnlyList<string>> GetInvalidMandatoryDocumentsAsync(Guid vehicleId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var vehicle = await dbContext.Vehicles.AsNoTracking().Include(v => v.Documents).FirstOrDefaultAsync(v => v.Id == vehicleId, cancellationToken);
        return vehicle is null
            ? ["RCA", "ITP"]
            : vehicle.InvalidMandatoryDocumentsDuring(from, to).Select(t => t.ToString().ToUpperInvariant()).ToList();
    }

    public async Task<IReadOnlyList<FleetVehicleInfo>> ListAllVehiclesAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Vehicles
            .AsNoTracking()
            .Where(v => v.Status != VehicleStatus.Decommissioned)
            .Select(ToInfoExpression)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FleetDocumentInfo>> ListDocumentsExpiringAsync(DateOnly until, CancellationToken cancellationToken = default)
    {
        var vehicles = await dbContext.Vehicles.AsNoTracking().Include(v => v.Documents)
            .Where(v => v.Status != VehicleStatus.Decommissioned)
            .ToListAsync(cancellationToken);

        // Only the latest document of each type counts: a renewed RCA replaces the expiring one.
        return vehicles
            .SelectMany(v => v.Documents
                .GroupBy(d => d.Type)
                .Select(g => g.OrderByDescending(d => d.ExpiresOn).First())
                .Where(d => d.ExpiresOn <= until)
                .Select(d => new FleetDocumentInfo(v.Id, v.PartnerId, v.RegistrationNumber, d.Type.ToString().ToUpperInvariant(), d.Number, d.ExpiresOn,
                    Vehicle.MandatoryDocuments.Contains(d.Type))))
            .OrderBy(d => d.ExpiresOn)
            .ToList();
    }
}
