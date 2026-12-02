using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentCar.Modules.Fleet.Application.Vehicles;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Files;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Api;

/// <summary>
/// Fleet management for staff. Operators/Mechanics only see their company's vehicles (tenant proxy).
/// </summary>
[ApiController]
[Route("api/fleet/vehicles")]
[Produces("application/json")]
[Authorize(Roles = Roles.Staff)]
public sealed class FleetController(IVehicleService vehicleService) : ControllerBase
{
    /// <summary>Search vehicles with optional filters and paging.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<VehicleListItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Search([FromQuery] VehicleSearchQuery query, CancellationToken cancellationToken)
    {
        var result = await vehicleService.SearchAsync(query, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }

    [HttpGet("{id:guid}", Name = "GetVehicle")]
    [ProducesResponseType<VehicleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await vehicleService.GetAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }

    [HttpPost]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<VehicleDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegisterVehicleRequest request, CancellationToken cancellationToken)
    {
        var result = await vehicleService.RegisterAsync(request, cancellationToken);
        return result.IsSuccess
            ? CreatedAtRoute("GetVehicle", new { id = result.Value.Id }, result.Value)
            : result.Error.ToProblem();
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<VehicleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, UpdateVehicleRequest request, CancellationToken cancellationToken)
    {
        var result = await vehicleService.UpdateAsync(id, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }

    /// <summary>Hard delete. Allowed only for Available or Decommissioned vehicles.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await vehicleService.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : result.Error.ToProblem();
    }

    /// <summary>Applies a state transition (Reserve, StartRental, Return, ...). Invalid transitions return 409.</summary>
    [HttpPost("{id:guid}/status")]
    [ProducesResponseType<VehicleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ChangeStatus(Guid id, ChangeVehicleStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await vehicleService.ChangeStatusAsync(id, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }

    /// <summary>Adds an RCA, CASCO, ITP or vignette document.</summary>
    /// <summary>Uploads a photo (JPEG / PNG, base64, max 5 MB, 12 per vehicle); it is shown on the public catalogue.</summary>
    [HttpPost("{id:guid}/photos")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<VehicleDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AddPhoto(Guid id, VehiclePhotoRequest request, CancellationToken cancellationToken)
    {
        var result = await vehicleService.AddPhotoAsync(id, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }

    [HttpDelete("{id:guid}/photos/{fileName}")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<VehicleDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RemovePhoto(Guid id, string fileName, CancellationToken cancellationToken)
    {
        var result = await vehicleService.RemovePhotoAsync(id, fileName, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }

    [HttpPost("{id:guid}/documents")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<VehicleDocumentDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddDocument(Guid id, AddVehicleDocumentRequest request, CancellationToken cancellationToken)
    {
        var result = await vehicleService.AddDocumentAsync(id, request, cancellationToken);
        return result.IsSuccess
            ? CreatedAtRoute("GetVehicle", new { id }, result.Value)
            : result.Error.ToProblem();
    }
}

/// <summary>Documents of the fleet (RCA, CASCO, ITP, vignette) that expire soon, for the operator's dashboard.</summary>
[ApiController]
[Route("api/fleet/documents")]
[Produces("application/json")]
[Authorize(Roles = Roles.Staff)]
public sealed class FleetDocumentsController(IVehicleService vehicleService) : ControllerBase
{
    /// <summary>The latest document of each type expiring within <paramref name="days"/> days (default 30) or already expired. Operators: their company.</summary>
    [HttpGet("expiring")]
    [ProducesResponseType<IReadOnlyList<ExpiringDocumentDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Expiring([FromQuery] Guid? partnerId, [FromQuery] int days = 30, CancellationToken cancellationToken = default)
    {
        var result = await vehicleService.ListExpiringDocumentsAsync(partnerId, days, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }
}

/// <summary>A vehicle as shown on the public marketplace (no VIN, documents, mileage or status details).</summary>
public sealed record PublicVehicleDto(
    Guid Id,
    Guid PartnerId,
    Guid LocationId,
    string Make,
    string Model,
    int Year,
    string Color,
    VehicleClass Class,
    FuelType FuelType,
    Transmission Transmission,
    int Seats,
    IReadOnlyList<string> Features,
    IReadOnlyList<string> Photos,
    bool IsBookable);

/// <summary>Public vehicle page of the search (anonymous). Decommissioned vehicles are not found.</summary>
[ApiController]
[Route("api/catalog/vehicles")]
[Produces("application/json")]
[AllowAnonymous]
public sealed class PublicVehiclesController(IFleetDirectory fleet, IFileStorage files) : ControllerBase
{
    /// <summary>An uploaded vehicle photo (only photos that belong to the vehicle are served).</summary>
    [HttpGet("{id:guid}/photos/{fileName}")]
    [Produces("image/jpeg", "image/png", "application/json")]
    public async Task<IActionResult> Photo(Guid id, string fileName, CancellationToken cancellationToken)
    {
        var vehicle = await fleet.GetVehicleAsync(id, cancellationToken);
        var url = Application.Vehicles.VehicleService.PhotoUrl(id, fileName);
        if (vehicle?.Photos is not { } photos || !photos.Contains(url)) return VehicleErrors.PhotoNotFound(fileName).ToProblem();
        var content = await files.ReadAsync(Application.Vehicles.VehicleService.PhotoKey(id, fileName), cancellationToken);
        if (content is null) return VehicleErrors.PhotoNotFound(fileName).ToProblem();
        Response.Headers.CacheControl = "public, max-age=86400";
        return File(content, fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
    }

    [HttpGet("{id:guid}")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RateLimitPolicies.Public)]
    [ProducesResponseType<PublicVehicleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var v = await fleet.GetVehicleAsync(id, cancellationToken);
        if (v is null || v.Status == "Decommissioned")
        {
            return Error.NotFound("Fleet.VehicleNotFound", $"Vehicle '{id}' was not found.").ToProblem();
        }

        return Ok(new PublicVehicleDto(v.VehicleId, v.PartnerId, v.LocationId, v.Make, v.Model, v.Year, v.Color, v.Class, v.FuelType,
            v.Transmission, v.Seats, v.Features ?? [], v.Photos ?? [], v.IsOperational));
    }
}
