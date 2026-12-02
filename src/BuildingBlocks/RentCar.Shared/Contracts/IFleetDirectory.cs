namespace RentCar.Shared.Contracts;

/// <summary>Public view of a vehicle, shared with modules other than Fleet.</summary>
/// <param name="IsAvailable">Physical status is Available right now.</param>
/// <param name="IsOperational">Not in service, damaged or decommissioned — i.e. it can be booked.</param>
public sealed record FleetVehicleInfo(
    Guid VehicleId,
    Guid PartnerId,
    Guid LocationId,
    string RegistrationNumber,
    string Make,
    string Model,
    VehicleClass Class,
    int Seats,
    bool IsAvailable,
    FuelType FuelType = FuelType.Petrol,
    Transmission Transmission = Transmission.Manual,
    IReadOnlyList<string>? Features = null,
    bool IsOperational = true,
    int Mileage = 0,
    string Status = "Available",
    int Year = 0,
    string Color = "",
    IReadOnlyList<string>? Photos = null);

/// <summary>The latest document of a type for a vehicle (renewals replace older ones).</summary>
/// <param name="IsMandatory">RCA and ITP: without them the vehicle cannot be rented.</param>
public sealed record FleetDocumentInfo(
    Guid VehicleId,
    Guid PartnerId,
    string RegistrationNumber,
    string Type,
    string Number,
    DateOnly ExpiresOn,
    bool IsMandatory);

/// <summary>Filters for finding bookable vehicles. Only operational vehicles are returned.</summary>
public sealed record FleetVehicleSearch
{
    public Guid? LocationId { get; init; }

    public Guid? PartnerId { get; init; }

    public VehicleClass? Class { get; init; }

    public FuelType? FuelType { get; init; }

    public Transmission? Transmission { get; init; }

    public int? MinSeats { get; init; }

    public IReadOnlyList<string>? Features { get; init; }

    /// <summary>When set (with <see cref="DocumentsValidTo"/>), only vehicles whose RCA and ITP are valid on every day of the interval.</summary>
    public DateOnly? DocumentsValidFrom { get; init; }

    public DateOnly? DocumentsValidTo { get; init; }
}

/// <summary>
/// Read-only view of the Fleet module for other modules. Implemented by Fleet and resolved from DI.
/// Not tenant-filtered: the caller is responsible for its own access checks.
/// </summary>
public interface IFleetDirectory
{
    Task<FleetVehicleInfo?> GetVehicleAsync(Guid vehicleId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FleetVehicleInfo>> GetVehiclesByPartnerAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<int> CountVehiclesAtLocationAsync(Guid locationId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FleetVehicleInfo>> SearchVehiclesAsync(FleetVehicleSearch search, CancellationToken cancellationToken = default);

    /// <summary>Mandatory documents (e.g. "RCA", "ITP") that are not valid on every day from <paramref name="from"/> to <paramref name="to"/>. Empty = OK.</summary>
    Task<IReadOnlyList<string>> GetInvalidMandatoryDocumentsAsync(Guid vehicleId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

    /// <summary>Every vehicle in use (not decommissioned), any status.</summary>
    Task<IReadOnlyList<FleetVehicleInfo>> ListAllVehiclesAsync(CancellationToken cancellationToken = default);

    /// <summary>For every vehicle in use, the latest document of each type (RCA, CASCO, ITP, vignette) expiring on or before <paramref name="until"/>.</summary>
    Task<IReadOnlyList<FleetDocumentInfo>> ListDocumentsExpiringAsync(DateOnly until, CancellationToken cancellationToken = default);
}
