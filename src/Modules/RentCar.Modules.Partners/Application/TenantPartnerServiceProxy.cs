using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Partners.Application;

/// <summary>
/// PROXY pattern (spec §12, #9) — protection proxy for multi-tenancy.
/// Same interface as the real <see cref="PartnerService"/>; every call is checked against
/// <see cref="ICurrentUser"/> before being forwarded:
/// <list type="bullet">
///   <item>Admin: everything is forwarded unchanged.</item>
///   <item>Operator / Mechanic: only their own company. Other companies look like they do not exist (404).</item>
///   <item>Company-level writes (create, update, suspend, delete): Admin only (403).</item>
///   <item>Location writes: Admin, or the Operator of that company (Mechanics are read-only).</item>
/// </list>
/// </summary>
internal sealed class TenantPartnerServiceProxy(IPartnerService inner, ICurrentUser currentUser) : IPartnerService
{
    public Task<Result<PagedResult<PartnerListItemDto>>> ListAsync(PartnerListQuery query, CancellationToken cancellationToken = default)
    {
        if (currentUser.IsAdmin())
        {
            return inner.ListAsync(query, cancellationToken);
        }

        if (currentUser.PartnerId is not { } ownPartnerId || !currentUser.IsInRole(UserRole.Operator, UserRole.Mechanic))
        {
            return Task.FromResult<Result<PagedResult<PartnerListItemDto>>>(
                new PagedResult<PartnerListItemDto>([], query.Page, query.PageSize, 0));
        }

        // Whatever filter the caller sent, a tenant only ever sees its own company.
        return inner.ListAsync(query with { PartnerId = ownPartnerId }, cancellationToken);
    }

    public Task<Result<PartnerDto>> GetAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        CanRead(partnerId) ? inner.GetAsync(partnerId, cancellationToken) : NotFound<PartnerDto>(partnerId);

    public Task<Result<PartnerDto>> CreateAsync(CreatePartnerRequest request, CancellationToken cancellationToken = default) =>
        currentUser.IsAdmin() ? inner.CreateAsync(request, cancellationToken) : Forbidden<PartnerDto>();

    public Task<Result<PartnerDto>> UpdateAsync(Guid partnerId, UpdatePartnerRequest request, CancellationToken cancellationToken = default) =>
        currentUser.IsAdmin() ? inner.UpdateAsync(partnerId, request, cancellationToken) : Forbidden<PartnerDto>();

    public Task<Result<PartnerDto>> SuspendAsync(Guid partnerId, SuspendPartnerRequest request, CancellationToken cancellationToken = default) =>
        currentUser.IsAdmin() ? inner.SuspendAsync(partnerId, request, cancellationToken) : Forbidden<PartnerDto>();

    public Task<Result<PartnerDto>> ActivateAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        currentUser.IsAdmin() ? inner.ActivateAsync(partnerId, cancellationToken) : Forbidden<PartnerDto>();

    public async Task<Result> DeleteAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        currentUser.IsAdmin() ? await inner.DeleteAsync(partnerId, cancellationToken) : PartnerErrors.Forbidden;

    public Task<Result<OrganizationNodeDto>> GetStructureAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        CanRead(partnerId) ? inner.GetStructureAsync(partnerId, cancellationToken) : NotFound<OrganizationNodeDto>(partnerId);

    public Task<Result<IReadOnlyList<LocationDto>>> ListLocationsAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        CanRead(partnerId) ? inner.ListLocationsAsync(partnerId, cancellationToken) : NotFound<IReadOnlyList<LocationDto>>(partnerId);

    public Task<Result<LocationDto>> GetLocationAsync(Guid partnerId, Guid locationId, CancellationToken cancellationToken = default) =>
        CanRead(partnerId) ? inner.GetLocationAsync(partnerId, locationId, cancellationToken) : NotFound<LocationDto>(partnerId);

    public Task<Result<LocationDto>> AddLocationAsync(Guid partnerId, LocationRequest request, CancellationToken cancellationToken = default) =>
        CheckLocationWrite(partnerId) is { } error
            ? Task.FromResult<Result<LocationDto>>(error)
            : inner.AddLocationAsync(partnerId, request, cancellationToken);

    public Task<Result<LocationDto>> UpdateLocationAsync(Guid partnerId, Guid locationId, LocationRequest request, CancellationToken cancellationToken = default) =>
        CheckLocationWrite(partnerId) is { } error
            ? Task.FromResult<Result<LocationDto>>(error)
            : inner.UpdateLocationAsync(partnerId, locationId, request, cancellationToken);

    public async Task<Result> RemoveLocationAsync(Guid partnerId, Guid locationId, CancellationToken cancellationToken = default) =>
        CheckLocationWrite(partnerId) is { } error
            ? error
            : await inner.RemoveLocationAsync(partnerId, locationId, cancellationToken);

    private bool CanRead(Guid partnerId) => currentUser.CanAccessPartner(partnerId);

    private Error? CheckLocationWrite(Guid partnerId)
    {
        if (!currentUser.CanAccessPartner(partnerId))
        {
            return PartnerErrors.NotFound(partnerId);
        }

        return currentUser.IsInRole(UserRole.Admin, UserRole.Operator) ? null : PartnerErrors.Forbidden;
    }

    private static Task<Result<T>> NotFound<T>(Guid partnerId) =>
        Task.FromResult<Result<T>>(PartnerErrors.NotFound(partnerId));

    private static Task<Result<T>> Forbidden<T>() =>
        Task.FromResult<Result<T>>(PartnerErrors.Forbidden);
}
