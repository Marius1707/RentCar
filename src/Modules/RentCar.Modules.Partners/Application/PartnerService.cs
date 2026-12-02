using FluentValidation;
using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Modules.Partners.Domain.Structure;
using RentCar.Shared.Contracts;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Partners.Application;

/// <summary>
/// Partner use cases. Controllers receive this interface; DI resolves it to
/// <see cref="TenantPartnerServiceProxy"/>, which wraps <see cref="PartnerService"/>.
/// </summary>
public interface IPartnerService
{
    Task<Result<PagedResult<PartnerListItemDto>>> ListAsync(PartnerListQuery query, CancellationToken cancellationToken = default);

    Task<Result<PartnerDto>> GetAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<PartnerDto>> CreateAsync(CreatePartnerRequest request, CancellationToken cancellationToken = default);

    Task<Result<PartnerDto>> UpdateAsync(Guid partnerId, UpdatePartnerRequest request, CancellationToken cancellationToken = default);

    Task<Result<PartnerDto>> SuspendAsync(Guid partnerId, SuspendPartnerRequest request, CancellationToken cancellationToken = default);

    Task<Result<PartnerDto>> ActivateAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result> DeleteAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<OrganizationNodeDto>> GetStructureAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<LocationDto>>> ListLocationsAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<LocationDto>> GetLocationAsync(Guid partnerId, Guid locationId, CancellationToken cancellationToken = default);

    Task<Result<LocationDto>> AddLocationAsync(Guid partnerId, LocationRequest request, CancellationToken cancellationToken = default);

    Task<Result<LocationDto>> UpdateLocationAsync(Guid partnerId, Guid locationId, LocationRequest request, CancellationToken cancellationToken = default);

    Task<Result> RemoveLocationAsync(Guid partnerId, Guid locationId, CancellationToken cancellationToken = default);
}

/// <summary>The real subject: business logic only, no access control.</summary>
internal sealed class PartnerService(
    IPartnerRepository repository,
    IFleetDirectory fleetDirectory,
    IValidator<CreatePartnerRequest> createValidator,
    IValidator<UpdatePartnerRequest> updateValidator,
    IValidator<SuspendPartnerRequest> suspendValidator,
    IValidator<LocationRequest> locationValidator,
    IValidator<PartnerListQuery> listValidator) : IPartnerService
{
    public async Task<Result<PagedResult<PartnerListItemDto>>> ListAsync(PartnerListQuery query, CancellationToken cancellationToken = default)
    {
        if (await listValidator.ValidateToErrorAsync(query, cancellationToken) is { } error)
        {
            return error;
        }

        var (items, total) = await repository.ListAsync(query, cancellationToken);
        return new PagedResult<PartnerListItemDto>(items.Select(p => p.ToListItem()).ToList(), query.Page, query.PageSize, total);
    }

    public async Task<Result<PartnerDto>> GetAsync(Guid partnerId, CancellationToken cancellationToken = default)
    {
        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        return partner is null ? PartnerErrors.NotFound(partnerId) : partner.ToDto();
    }

    public async Task<Result<PartnerDto>> CreateAsync(CreatePartnerRequest request, CancellationToken cancellationToken = default)
    {
        if (await createValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        var idno = request.Idno.Trim();
        if (await repository.IdnoExistsAsync(idno, cancellationToken))
        {
            return PartnerErrors.DuplicateIdno(idno);
        }

        var partner = Partner.Register(request.Name, idno, request.ContactEmail, request.ContactPhone, request.ContactPerson, request.Website);
        repository.Add(partner);

        return await SaveAndMap(partner, cancellationToken);
    }

    public async Task<Result<PartnerDto>> UpdateAsync(Guid partnerId, UpdatePartnerRequest request, CancellationToken cancellationToken = default)
    {
        if (await updateValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        partner.UpdateDetails(request.Name, request.ContactEmail, request.ContactPhone, request.ContactPerson, request.Website);
        return await SaveAndMap(partner, cancellationToken);
    }

    public async Task<Result<PartnerDto>> SuspendAsync(Guid partnerId, SuspendPartnerRequest request, CancellationToken cancellationToken = default)
    {
        if (await suspendValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        var suspended = partner.Suspend(request.Reason);
        return suspended.IsFailure ? suspended.Error : await SaveAndMap(partner, cancellationToken);
    }

    public async Task<Result<PartnerDto>> ActivateAsync(Guid partnerId, CancellationToken cancellationToken = default)
    {
        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        var activated = partner.Activate();
        return activated.IsFailure ? activated.Error : await SaveAndMap(partner, cancellationToken);
    }

    public async Task<Result> DeleteAsync(Guid partnerId, CancellationToken cancellationToken = default)
    {
        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        var vehicles = await fleetDirectory.GetVehiclesByPartnerAsync(partnerId, cancellationToken);
        if (vehicles.Count > 0)
        {
            return PartnerErrors.HasVehicles(vehicles.Count);
        }

        repository.Remove(partner);
        return await repository.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result<OrganizationNodeDto>> GetStructureAsync(Guid partnerId, CancellationToken cancellationToken = default)
    {
        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        var vehicles = await fleetDirectory.GetVehiclesByPartnerAsync(partnerId, cancellationToken);
        return OrganizationTreeBuilder.Build(partner, vehicles).ToDto();
    }

    public async Task<Result<IReadOnlyList<LocationDto>>> ListLocationsAsync(Guid partnerId, CancellationToken cancellationToken = default)
    {
        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        return Result.Success<IReadOnlyList<LocationDto>>(
            partner.Locations.OrderBy(l => l.Name).Select(l => l.ToDto()).ToList());
    }

    public async Task<Result<LocationDto>> GetLocationAsync(Guid partnerId, Guid locationId, CancellationToken cancellationToken = default)
    {
        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        var location = partner.FindLocation(locationId);
        return location is null ? PartnerErrors.LocationNotFound(locationId) : location.ToDto();
    }

    public async Task<Result<LocationDto>> AddLocationAsync(Guid partnerId, LocationRequest request, CancellationToken cancellationToken = default)
    {
        if (await locationValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        var added = partner.AddLocation(request.ToDetails());
        if (added.IsFailure)
        {
            return added.Error;
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : added.Value.ToDto();
    }

    public async Task<Result<LocationDto>> UpdateLocationAsync(Guid partnerId, Guid locationId, LocationRequest request, CancellationToken cancellationToken = default)
    {
        if (await locationValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        var updated = partner.UpdateLocation(locationId, request.ToDetails());
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : updated.Value.ToDto();
    }

    public async Task<Result> RemoveLocationAsync(Guid partnerId, Guid locationId, CancellationToken cancellationToken = default)
    {
        var partner = await repository.GetByIdAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            return PartnerErrors.NotFound(partnerId);
        }

        var vehicleCount = await fleetDirectory.CountVehiclesAtLocationAsync(locationId, cancellationToken);
        if (vehicleCount > 0)
        {
            return PartnerErrors.LocationHasVehicles(vehicleCount);
        }

        var removed = partner.RemoveLocation(locationId);
        return removed.IsFailure ? removed : await repository.SaveChangesAsync(cancellationToken);
    }

    private async Task<Result<PartnerDto>> SaveAndMap(Partner partner, CancellationToken cancellationToken)
    {
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : partner.ToDto();
    }
}
