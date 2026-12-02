using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Application.Vehicles;

/// <summary>
/// PROXY pattern (spec §12, #9) — multi-tenant protection proxy for Fleet.
/// Wraps the real <see cref="VehicleService"/> behind the same <see cref="IVehicleService"/> interface:
/// <list type="bullet">
///   <item>Admin: unrestricted.</item>
///   <item>Operator / Mechanic: search is forced to their company; vehicles of another company are reported as not found.</item>
///   <item>Register / update / delete / documents: Admin or Operator. Status changes: also Mechanic (service, inspections).</item>
/// </list>
/// </summary>
internal sealed class TenantVehicleServiceProxy(IVehicleService inner, ICurrentUser currentUser) : IVehicleService
{
    private static readonly UserRole[] Managers = [UserRole.Admin, UserRole.Operator];
    private static readonly UserRole[] StatusChangers = [UserRole.Admin, UserRole.Operator, UserRole.Mechanic];

    public Task<Result<PagedResult<VehicleListItemDto>>> SearchAsync(VehicleSearchQuery query, CancellationToken cancellationToken = default)
    {
        if (currentUser.IsAdmin())
        {
            return inner.SearchAsync(query, cancellationToken);
        }

        if (currentUser.PartnerId is not { } ownPartnerId || !currentUser.IsInRole(UserRole.Operator, UserRole.Mechanic))
        {
            return Task.FromResult<Result<PagedResult<VehicleListItemDto>>>(
                new PagedResult<VehicleListItemDto>([], query.Page, query.PageSize, 0));
        }

        return inner.SearchAsync(query with { PartnerId = ownPartnerId }, cancellationToken);
    }

    public async Task<Result<VehicleDto>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await inner.GetAsync(id, cancellationToken);
        return result.IsSuccess && !currentUser.CanAccessPartner(result.Value.PartnerId)
            ? VehicleErrors.NotFound(id)
            : result;
    }

    public Task<Result<VehicleDto>> RegisterAsync(RegisterVehicleRequest request, CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsInRole(Managers) || !currentUser.CanAccessPartner(request.PartnerId))
        {
            return Task.FromResult<Result<VehicleDto>>(VehicleErrors.Forbidden);
        }

        return inner.RegisterAsync(request, cancellationToken);
    }

    public async Task<Result<VehicleDto>> UpdateAsync(Guid id, UpdateVehicleRequest request, CancellationToken cancellationToken = default) =>
        await CheckAccessAsync(id, Managers, cancellationToken) is { } error
            ? error
            : await inner.UpdateAsync(id, request, cancellationToken);

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        await CheckAccessAsync(id, Managers, cancellationToken) is { } error
            ? error
            : await inner.DeleteAsync(id, cancellationToken);

    public async Task<Result<VehicleDto>> ChangeStatusAsync(Guid id, ChangeVehicleStatusRequest request, CancellationToken cancellationToken = default) =>
        await CheckAccessAsync(id, StatusChangers, cancellationToken) is { } error
            ? error
            : await inner.ChangeStatusAsync(id, request, cancellationToken);

    public async Task<Result<VehicleDocumentDto>> AddDocumentAsync(Guid id, AddVehicleDocumentRequest request, CancellationToken cancellationToken = default) =>
        await CheckAccessAsync(id, Managers, cancellationToken) is { } error
            ? error
            : await inner.AddDocumentAsync(id, request, cancellationToken);

    public Task<Result<IReadOnlyList<ExpiringDocumentDto>>> ListExpiringDocumentsAsync(Guid? partnerId, int days, CancellationToken cancellationToken = default)
    {
        if (currentUser.IsAdmin()) return inner.ListExpiringDocumentsAsync(partnerId, days, cancellationToken);
        if (currentUser.PartnerId is not { } ownPartnerId || !currentUser.IsInRole(UserRole.Operator, UserRole.Mechanic))
        {
            return Task.FromResult<Result<IReadOnlyList<ExpiringDocumentDto>>>(VehicleErrors.Forbidden);
        }

        return inner.ListExpiringDocumentsAsync(ownPartnerId, days, cancellationToken); // only the own company
    }

    public async Task<Result<VehicleDto>> AddPhotoAsync(Guid id, VehiclePhotoRequest request, CancellationToken cancellationToken = default) =>
        await CheckAccessAsync(id, Managers, cancellationToken) is { } error ? error : await inner.AddPhotoAsync(id, request, cancellationToken);

    public async Task<Result<VehicleDto>> RemovePhotoAsync(Guid id, string fileName, CancellationToken cancellationToken = default) =>
        await CheckAccessAsync(id, Managers, cancellationToken) is { } error ? error : await inner.RemovePhotoAsync(id, fileName, cancellationToken);

    /// <summary>Null when allowed; NotFound when the vehicle belongs to another company; Forbidden when the role may not write.</summary>
    private async Task<Error?> CheckAccessAsync(Guid vehicleId, UserRole[] allowedRoles, CancellationToken cancellationToken)
    {
        var vehicle = await inner.GetAsync(vehicleId, cancellationToken);
        if (vehicle.IsFailure)
        {
            return vehicle.Error;
        }

        if (!currentUser.CanAccessPartner(vehicle.Value.PartnerId))
        {
            return VehicleErrors.NotFound(vehicleId);
        }

        return currentUser.IsInRole(allowedRoles) ? null : VehicleErrors.Forbidden;
    }
}
