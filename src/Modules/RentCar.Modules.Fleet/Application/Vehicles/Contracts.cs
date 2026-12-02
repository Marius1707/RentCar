using RentCar.Modules.Fleet.Domain.Vehicles;

namespace RentCar.Modules.Fleet.Application.Vehicles;

/// <summary>Vehicle data common to register and update requests (validated by one shared validator).</summary>
public interface IVehicleDetails
{
    Guid CurrentLocationId { get; }
    string RegistrationNumber { get; }
    string Make { get; }
    string Model { get; }
    int Year { get; }
    int Mileage { get; }
    FuelType FuelType { get; }
    Transmission Transmission { get; }
    int Seats { get; }
    VehicleClass Class { get; }
    string Color { get; }
    IReadOnlyList<string>? Photos { get; }
    IReadOnlyList<string>? Features { get; }
}

public sealed record RegisterVehicleRequest(
    Guid PartnerId,
    Guid CurrentLocationId,
    string Vin,
    string RegistrationNumber,
    string Make,
    string Model,
    int Year,
    int Mileage,
    FuelType FuelType,
    Transmission Transmission,
    int Seats,
    VehicleClass Class,
    string Color,
    IReadOnlyList<string>? Photos,
    IReadOnlyList<string>? Features) : IVehicleDetails;

public sealed record UpdateVehicleRequest(
    Guid CurrentLocationId,
    string RegistrationNumber,
    string Make,
    string Model,
    int Year,
    int Mileage,
    FuelType FuelType,
    Transmission Transmission,
    int Seats,
    VehicleClass Class,
    string Color,
    IReadOnlyList<string>? Photos,
    IReadOnlyList<string>? Features) : IVehicleDetails;

public sealed record ChangeVehicleStatusRequest(VehicleTransition Transition, string? Reason);

public sealed record AddVehicleDocumentRequest(
    VehicleDocumentType Type,
    string Number,
    DateOnly ValidFrom,
    DateOnly ExpiresOn);

/// <summary>Search filters (spec §2/§3). All filters are optional and combined with AND.</summary>
public sealed record VehicleSearchQuery
{
    /// <summary>Free text matched against VIN, registration number, make and model.</summary>
    public string? Text { get; init; }

    public Guid? PartnerId { get; init; }

    public Guid? LocationId { get; init; }

    public VehicleStatus? Status { get; init; }

    public VehicleClass? Class { get; init; }

    public FuelType? FuelType { get; init; }

    public Transmission? Transmission { get; init; }

    public int? MinSeats { get; init; }

    public int? YearFrom { get; init; }

    public int? YearTo { get; init; }

    /// <summary>Vehicle must have all these features.</summary>
    public IReadOnlyList<string>? Features { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 20;
}

public sealed record VehicleDocumentDto(
    Guid Id,
    VehicleDocumentType Type,
    string Number,
    DateOnly ValidFrom,
    DateOnly ExpiresOn,
    bool IsExpired,
    int DaysUntilExpiry);

public sealed record VehicleDto(
    Guid Id,
    Guid PartnerId,
    Guid CurrentLocationId,
    string Vin,
    string RegistrationNumber,
    string Make,
    string Model,
    int Year,
    int Mileage,
    FuelType FuelType,
    Transmission Transmission,
    int Seats,
    VehicleClass Class,
    string Color,
    IReadOnlyList<string> Photos,
    IReadOnlyList<string> Features,
    VehicleStatus Status,
    IReadOnlyList<VehicleDocumentDto> Documents,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record VehicleListItemDto(
    Guid Id,
    Guid PartnerId,
    Guid CurrentLocationId,
    string RegistrationNumber,
    string Make,
    string Model,
    int Year,
    FuelType FuelType,
    Transmission Transmission,
    int Seats,
    VehicleClass Class,
    VehicleStatus Status);

internal static class VehicleMappings
{
    public static VehicleDto ToDto(this Vehicle v, DateOnly today) => new(
        v.Id,
        v.PartnerId,
        v.CurrentLocationId,
        v.Vin,
        v.RegistrationNumber,
        v.Make,
        v.Model,
        v.Year,
        v.Mileage,
        v.FuelType,
        v.Transmission,
        v.Seats,
        v.Class,
        v.Color,
        v.Photos.ToList(),
        v.Features.ToList(),
        v.Status,
        v.Documents.OrderBy(d => d.Type).ThenByDescending(d => d.ExpiresOn).Select(d => d.ToDto(today)).ToList(),
        v.CreatedAt,
        v.UpdatedAt);

    public static VehicleDocumentDto ToDto(this VehicleDocument d, DateOnly today) => new(
        d.Id,
        d.Type,
        d.Number,
        d.ValidFrom,
        d.ExpiresOn,
        d.IsExpiredOn(today),
        d.DaysUntilExpiry(today));

    public static VehicleListItemDto ToListItem(this Vehicle v) => new(
        v.Id,
        v.PartnerId,
        v.CurrentLocationId,
        v.RegistrationNumber,
        v.Make,
        v.Model,
        v.Year,
        v.FuelType,
        v.Transmission,
        v.Seats,
        v.Class,
        v.Status);
}

/// <summary>A photo uploaded by the company (JPEG / PNG, base64; a data: URL prefix is accepted).</summary>
public sealed record VehiclePhotoRequest(string ImageBase64);

/// <summary>The latest document of a type of one of the company's vehicles, valid until <see cref="ExpiresOn"/> (spec §2: alerts at 30 / 7 / 1 days).</summary>
public sealed record ExpiringDocumentDto(
    Guid VehicleId,
    Guid PartnerId,
    string RegistrationNumber,
    string Make,
    string Model,
    VehicleDocumentType Type,
    string Number,
    DateOnly ExpiresOn,
    int DaysLeft,
    bool IsExpired,
    bool IsMandatory);
