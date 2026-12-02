using FluentValidation;
using RentCar.Shared.Validation;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Shared.Contracts;
using RentCar.Shared.Files;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Fleet.Application.Vehicles;

public interface IVehicleService
{
    Task<Result<VehicleDto>> RegisterAsync(RegisterVehicleRequest request, CancellationToken cancellationToken = default);

    Task<Result<VehicleDto>> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<VehicleListItemDto>>> SearchAsync(VehicleSearchQuery query, CancellationToken cancellationToken = default);

    Task<Result<VehicleDto>> UpdateAsync(Guid id, UpdateVehicleRequest request, CancellationToken cancellationToken = default);

    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Result<VehicleDto>> ChangeStatusAsync(Guid id, ChangeVehicleStatusRequest request, CancellationToken cancellationToken = default);

    Task<Result<VehicleDocumentDto>> AddDocumentAsync(Guid id, AddVehicleDocumentRequest request, CancellationToken cancellationToken = default);

    /// <summary>The latest document of each type that expires within <paramref name="days"/> days (or already expired), for one company or all.</summary>
    Task<Result<IReadOnlyList<ExpiringDocumentDto>>> ListExpiringDocumentsAsync(Guid? partnerId, int days, CancellationToken cancellationToken = default);

    /// <summary>Stores the photo (IFileStorage) and adds its public URL to the vehicle.</summary>
    Task<Result<VehicleDto>> AddPhotoAsync(Guid id, VehiclePhotoRequest request, CancellationToken cancellationToken = default);

    /// <summary>Removes the photo with this file name (the last segment of its URL) and deletes the file.</summary>
    Task<Result<VehicleDto>> RemovePhotoAsync(Guid id, string fileName, CancellationToken cancellationToken = default);
}

internal sealed class VehicleService(
    IVehicleRepository repository,
    TimeProvider timeProvider,
    IClock clock,
    IValidator<RegisterVehicleRequest> registerValidator,
    IValidator<UpdateVehicleRequest> updateValidator,
    IValidator<ChangeVehicleStatusRequest> changeStatusValidator,
    IValidator<AddVehicleDocumentRequest> addDocumentValidator,
    IValidator<VehicleSearchQuery> searchValidator,
    IPartnerDirectory partnerDirectory,
    IFileStorage files) : IVehicleService
{
    public const int MaxPhotos = 12;
    private const int MaxPhotoBytes = 5 * 1024 * 1024;

    /// <summary>Public URL of an uploaded photo (served anonymously by the catalogue).</summary>
    public static string PhotoUrl(Guid vehicleId, string fileName) => $"/api/catalog/vehicles/{vehicleId}/photos/{fileName}";

    /// <summary>Storage key of an uploaded photo.</summary>
    public static string PhotoKey(Guid vehicleId, string fileName) => $"vehicle-photos/{vehicleId:N}/{fileName}";

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    private DateOnly Today => clock.Today; // local date: document validity is a calendar rule

    public async Task<Result<VehicleDto>> RegisterAsync(RegisterVehicleRequest request, CancellationToken cancellationToken = default)
    {
        if (await registerValidator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
        {
            return validationError;
        }

        var vin = Vehicle.NormalizeIdentifier(request.Vin);
        if (await repository.VinExistsAsync(vin, cancellationToken))
        {
            return VehicleErrors.DuplicateVin(vin);
        }

        var registrationNumber = Vehicle.NormalizeIdentifier(request.RegistrationNumber);
        if (await repository.RegistrationNumberExistsAsync(registrationNumber, null, cancellationToken))
        {
            return VehicleErrors.DuplicateRegistrationNumber(registrationNumber);
        }

        // Cross-module check through the Shared contract (Partners implements it).
        if (!await partnerDirectory.LocationBelongsToPartnerAsync(request.PartnerId, request.CurrentLocationId, cancellationToken))
        {
            return VehicleErrors.UnknownLocation(request.PartnerId, request.CurrentLocationId);
        }

        var vehicle = Vehicle.Register(
            request.PartnerId,
            request.CurrentLocationId,
            request.Vin,
            request.RegistrationNumber,
            request.Make,
            request.Model,
            request.Year,
            request.Mileage,
            request.FuelType,
            request.Transmission,
            request.Seats,
            request.Class,
            request.Color,
            request.Photos,
            request.Features,
            UtcNow);

        repository.Add(vehicle);

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : vehicle.ToDto(Today);
    }

    public async Task<Result<VehicleDto>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var vehicle = await repository.GetByIdAsync(id, includeDocuments: true, cancellationToken);
        return vehicle is null ? VehicleErrors.NotFound(id) : vehicle.ToDto(Today);
    }

    public async Task<Result<PagedResult<VehicleListItemDto>>> SearchAsync(VehicleSearchQuery query, CancellationToken cancellationToken = default)
    {
        if (await searchValidator.ValidateToErrorAsync(query, cancellationToken) is { } validationError)
        {
            return validationError;
        }

        var (items, total) = await repository.SearchAsync(query, cancellationToken);
        return new PagedResult<VehicleListItemDto>(
            items.Select(v => v.ToListItem()).ToList(),
            query.Page,
            query.PageSize,
            total);
    }

    public async Task<Result<VehicleDto>> UpdateAsync(Guid id, UpdateVehicleRequest request, CancellationToken cancellationToken = default)
    {
        if (await updateValidator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
        {
            return validationError;
        }

        var vehicle = await repository.GetByIdAsync(id, includeDocuments: true, cancellationToken);
        if (vehicle is null)
        {
            return VehicleErrors.NotFound(id);
        }

        var registrationNumber = Vehicle.NormalizeIdentifier(request.RegistrationNumber);
        if (await repository.RegistrationNumberExistsAsync(registrationNumber, id, cancellationToken))
        {
            return VehicleErrors.DuplicateRegistrationNumber(registrationNumber);
        }

        if (!await partnerDirectory.LocationBelongsToPartnerAsync(vehicle.PartnerId, request.CurrentLocationId, cancellationToken))
        {
            return VehicleErrors.UnknownLocation(vehicle.PartnerId, request.CurrentLocationId);
        }

        var updated = vehicle.UpdateDetails(
            request.RegistrationNumber,
            request.Make,
            request.Model,
            request.Year,
            request.Mileage,
            request.FuelType,
            request.Transmission,
            request.Seats,
            request.Class,
            request.Color,
            request.CurrentLocationId,
            request.Photos,
            request.Features,
            UtcNow);

        if (updated.IsFailure)
        {
            return updated.Error;
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : vehicle.ToDto(Today);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var vehicle = await repository.GetByIdAsync(id, includeDocuments: true, cancellationToken);
        if (vehicle is null)
        {
            return VehicleErrors.NotFound(id);
        }

        if (!vehicle.State.CanBeDeleted)
        {
            return VehicleErrors.CannotDelete(vehicle.Status);
        }

        repository.Remove(vehicle);
        return await repository.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result<VehicleDto>> ChangeStatusAsync(Guid id, ChangeVehicleStatusRequest request, CancellationToken cancellationToken = default)
    {
        if (await changeStatusValidator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
        {
            return validationError;
        }

        var vehicle = await repository.GetByIdAsync(id, includeDocuments: true, cancellationToken);
        if (vehicle is null)
        {
            return VehicleErrors.NotFound(id);
        }

        var transitioned = vehicle.Apply(request.Transition, UtcNow, request.Reason, Today);
        if (transitioned.IsFailure)
        {
            return transitioned.Error;
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : vehicle.ToDto(Today);
    }

    public async Task<Result<VehicleDocumentDto>> AddDocumentAsync(Guid id, AddVehicleDocumentRequest request, CancellationToken cancellationToken = default)
    {
        if (await addDocumentValidator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
        {
            return validationError;
        }

        var vehicle = await repository.GetByIdAsync(id, includeDocuments: true, cancellationToken);
        if (vehicle is null)
        {
            return VehicleErrors.NotFound(id);
        }

        var added = vehicle.AddDocument(request.Type, request.Number, request.ValidFrom, request.ExpiresOn, UtcNow);
        if (added.IsFailure)
        {
            return added.Error;
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : added.Value.ToDto(Today);
    }

    public async Task<Result<IReadOnlyList<ExpiringDocumentDto>>> ListExpiringDocumentsAsync(Guid? partnerId, int days, CancellationToken cancellationToken = default)
    {
        var until = Today.AddDays(Math.Clamp(days, 0, 365));
        var vehicles = await repository.ListWithDocumentsAsync(partnerId, cancellationToken);
        return vehicles
            .SelectMany(v => v.Documents
                .GroupBy(d => d.Type)
                .Select(g => g.OrderByDescending(d => d.ExpiresOn).First()) // a renewal replaces the expiring document
                .Where(d => d.ExpiresOn <= until)
                .Select(d => new ExpiringDocumentDto(v.Id, v.PartnerId, v.RegistrationNumber, v.Make, v.Model, d.Type, d.Number, d.ExpiresOn,
                    d.ExpiresOn.DayNumber - Today.DayNumber, d.ExpiresOn < Today, Vehicle.MandatoryDocuments.Contains(d.Type))))
            .OrderBy(d => d.ExpiresOn)
            .ToList();
    }

    public async Task<Result<VehicleDto>> AddPhotoAsync(Guid id, VehiclePhotoRequest request, CancellationToken cancellationToken = default)
    {
        var vehicle = await repository.GetByIdAsync(id, includeDocuments: true, cancellationToken);
        if (vehicle is null) return VehicleErrors.NotFound(id);
        if (DecodeImage(request.ImageBase64) is not { } image) return VehicleErrors.InvalidPhoto;
        if (vehicle.Photos.Count >= MaxPhotos) return VehicleErrors.TooManyPhotos(MaxPhotos);

        var fileName = $"{Guid.CreateVersion7():N}.{image.Extension}";
        await files.SaveAsync($"vehicle-photos/{id:N}", fileName, image.ContentType, image.Bytes, cancellationToken);
        var added = vehicle.AddPhoto(PhotoUrl(id, fileName), MaxPhotos, UtcNow);
        if (added.IsFailure) return added.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : vehicle.ToDto(Today);
    }

    public async Task<Result<VehicleDto>> RemovePhotoAsync(Guid id, string fileName, CancellationToken cancellationToken = default)
    {
        var vehicle = await repository.GetByIdAsync(id, includeDocuments: true, cancellationToken);
        if (vehicle is null) return VehicleErrors.NotFound(id);
        var url = vehicle.Photos.FirstOrDefault(p => p.EndsWith("/" + fileName, StringComparison.Ordinal) || p == fileName);
        if (url is null || !vehicle.RemovePhoto(url, UtcNow)) return VehicleErrors.PhotoNotFound(fileName);

        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;
        if (url.StartsWith(PhotoUrl(id, ""), StringComparison.Ordinal)) await files.DeleteAsync(PhotoKey(id, fileName), cancellationToken);
        return vehicle.ToDto(Today);
    }

    private sealed record DecodedImage(byte[] Bytes, string ContentType, string Extension);

    /// <summary>JPEG / PNG only, recognised by their header; at most 5 MB.</summary>
    private static DecodedImage? DecodeImage(string base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        var comma = base64.IndexOf(',');
        if (base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0) base64 = base64[(comma + 1)..];
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64.Trim());
        }
        catch (FormatException)
        {
            return null;
        }

        if (bytes.Length is 0 or > MaxPhotoBytes) return null;
        if (bytes is [0xFF, 0xD8, 0xFF, ..]) return new DecodedImage(bytes, "image/jpeg", "jpg");
        if (bytes is [0x89, 0x50, 0x4E, 0x47, ..]) return new DecodedImage(bytes, "image/png", "png");
        return null;
    }
}
