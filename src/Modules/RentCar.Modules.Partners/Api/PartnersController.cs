using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentCar.Modules.Partners.Application;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Partners.Api;

/// <summary>
/// Rental companies. Reads: staff (Operators/Mechanics see only their own company — enforced by the tenant proxy).
/// Writes: Admin only.
/// </summary>
[ApiController]
[Route("api/partners")]
[Produces("application/json")]
[Authorize(Roles = Roles.Staff)]
public sealed class PartnersController(IPartnerService partners) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<PartnerListItemDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] PartnerListQuery query, CancellationToken cancellationToken) =>
        ToResponse(await partners.ListAsync(query, cancellationToken));

    [HttpGet("{partnerId:guid}", Name = "GetPartner")]
    [ProducesResponseType<PartnerDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid partnerId, CancellationToken cancellationToken) =>
        ToResponse(await partners.GetAsync(partnerId, cancellationToken));

    /// <summary>Company → Locations → Vehicles tree with totals (vehicles, available, seats) per node.</summary>
    [HttpGet("{partnerId:guid}/structure")]
    [ProducesResponseType<OrganizationNodeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Structure(Guid partnerId, CancellationToken cancellationToken) =>
        ToResponse(await partners.GetStructureAsync(partnerId, cancellationToken));

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<PartnerDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreatePartnerRequest request, CancellationToken cancellationToken)
    {
        var result = await partners.CreateAsync(request, cancellationToken);
        return result.IsSuccess
            ? CreatedAtRoute("GetPartner", new { partnerId = result.Value.Id }, result.Value)
            : result.Error.ToProblem();
    }

    [HttpPut("{partnerId:guid}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<PartnerDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid partnerId, UpdatePartnerRequest request, CancellationToken cancellationToken) =>
        ToResponse(await partners.UpdateAsync(partnerId, request, cancellationToken));

    [HttpPost("{partnerId:guid}/suspend")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<PartnerDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Suspend(Guid partnerId, SuspendPartnerRequest request, CancellationToken cancellationToken) =>
        ToResponse(await partners.SuspendAsync(partnerId, request, cancellationToken));

    [HttpPost("{partnerId:guid}/activate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<PartnerDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Activate(Guid partnerId, CancellationToken cancellationToken) =>
        ToResponse(await partners.ActivateAsync(partnerId, cancellationToken));

    /// <summary>Deletes a company. Refused while it still has vehicles in the fleet.</summary>
    [HttpDelete("{partnerId:guid}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid partnerId, CancellationToken cancellationToken)
    {
        var result = await partners.DeleteAsync(partnerId, cancellationToken);
        return result.IsSuccess ? NoContent() : result.Error.ToProblem();
    }

    private IActionResult ToResponse<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>Branches of a company. Reads: staff of that company or Admin. Writes: Admin or the company's Operator.</summary>
[ApiController]
[Route("api/partners/{partnerId:guid}/locations")]
[Produces("application/json")]
[Authorize(Roles = Roles.Staff)]
public sealed class LocationsController(IPartnerService partners) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<LocationDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(Guid partnerId, CancellationToken cancellationToken) =>
        ToResponse(await partners.ListLocationsAsync(partnerId, cancellationToken));

    [HttpGet("{locationId:guid}", Name = "GetLocation")]
    [ProducesResponseType<LocationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid partnerId, Guid locationId, CancellationToken cancellationToken) =>
        ToResponse(await partners.GetLocationAsync(partnerId, locationId, cancellationToken));

    [HttpPost]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<LocationDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Add(Guid partnerId, LocationRequest request, CancellationToken cancellationToken)
    {
        var result = await partners.AddLocationAsync(partnerId, request, cancellationToken);
        return result.IsSuccess
            ? CreatedAtRoute("GetLocation", new { partnerId, locationId = result.Value.Id }, result.Value)
            : result.Error.ToProblem();
    }

    [HttpPut("{locationId:guid}")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<LocationDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid partnerId, Guid locationId, LocationRequest request, CancellationToken cancellationToken) =>
        ToResponse(await partners.UpdateLocationAsync(partnerId, locationId, request, cancellationToken));

    /// <summary>Removes a branch. Refused while vehicles are still assigned to it.</summary>
    [HttpDelete("{locationId:guid}")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Remove(Guid partnerId, Guid locationId, CancellationToken cancellationToken)
    {
        var result = await partners.RemoveLocationAsync(partnerId, locationId, cancellationToken);
        return result.IsSuccess ? NoContent() : result.Error.ToProblem();
    }

    private IActionResult ToResponse<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>Public marketplace catalogue: where cars can be picked up. Anonymous (used by the search page).</summary>
[ApiController]
[Route("api/catalog/locations")]
[Produces("application/json")]
[AllowAnonymous]
public sealed class PublicLocationsController(IPublicPartnerCatalog catalog) : ControllerBase
{
    /// <summary>Active locations of active companies (no contacts or tenant data).</summary>
    [HttpGet]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RateLimitPolicies.Public)]
    [ProducesResponseType<IReadOnlyList<PublicLocationDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await catalog.ListLocationsAsync(cancellationToken));
}
