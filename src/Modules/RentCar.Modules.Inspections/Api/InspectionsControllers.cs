using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Inspections.Api;

/// <summary>
/// Inspections at pickup, return and in the workshop: operators and mechanics fill them in; the client reads its own
/// and confirms them (OTP or drawn signature). Access rules are in the multi-tenant proxy.
/// </summary>
[ApiController]
[Route("api/inspections")]
[Produces("application/json")]
[Authorize(Roles = Roles.Staff + "," + Roles.Client)]
public sealed class InspectionsController(IInspectionApi inspections) : ControllerBase
{
    /// <summary>Starts a Draft inspection with the checklist of its kind (Pickup / Return need the booking, Maintenance the vehicle).</summary>
    [HttpPost]
    [Authorize(Roles = Roles.Staff)]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(CreateInspectionRequest request, CancellationToken ct)
    {
        var result = await inspections.CreateAsync(request, ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.Error.ToProblem();
    }

    [HttpGet]
    [Authorize(Roles = Roles.Staff + "," + Roles.Client)]
    [ProducesResponseType<IReadOnlyList<InspectionDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] Guid? partnerId, [FromQuery] Guid? bookingId, [FromQuery] Guid? vehicleId,
        [FromQuery] InspectionKind? kind, [FromQuery] InspectionStatus? status, [FromQuery] Guid? inspectorId, CancellationToken ct) =>
        Respond(await inspections.ListAsync(new InspectionFilter(partnerId, bookingId, vehicleId, kind, status, InspectorId: inspectorId), ct));

    /// <summary>The inspections of a local day (default today): pickups, returns (also overdue) and open quality checks of work orders.</summary>
    [HttpGet("agenda")]
    [Authorize(Roles = Roles.Staff)]
    [ProducesResponseType<InspectionAgendaDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Agenda([FromQuery] Guid? partnerId, [FromQuery] DateOnly? date, CancellationToken ct) =>
        Respond(await inspections.GetAgendaAsync(partnerId, date, ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Respond(await inspections.GetAsync(id, ct));

    /// <summary>The vehicle sketch: vehicle → zones → components → damages, with damage counts and maximum severity per node.</summary>
    [HttpGet("{id:guid}/tree")]
    [ProducesResponseType<TreeNodeDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Tree(Guid id, CancellationToken ct) => Respond(await inspections.GetTreeAsync(id, ct));

    [HttpPut("{id:guid}/readings")]
    [Authorize(Roles = Roles.Staff)]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Readings(Guid id, ReadingsRequest request, CancellationToken ct) => Respond(await inspections.RecordReadingsAsync(id, request, ct));

    [HttpPut("{id:guid}/checklist")]
    [Authorize(Roles = Roles.Staff)]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Checklist(Guid id, ChecklistRequest request, CancellationToken ct) => Respond(await inspections.AnswerChecklistAsync(id, request, ct));

    /// <summary>Adds a damage (zone, component, type, severity 1–5, description, JPEG / PNG photos in base64).</summary>
    [HttpPost("{id:guid}/damages")]
    [Authorize(Roles = Roles.Staff)]
    [RequestSizeLimit(30_000_000)]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AddDamage(Guid id, AddDamageRequest request, CancellationToken ct) => Respond(await inspections.AddDamageAsync(id, request, ct));

    /// <summary>A damage found after the booking was closed (e.g. while cleaning): its own damage case; approved, it is invoiced separately.</summary>
    [HttpPost("{id:guid}/late-damages")]
    [Authorize(Roles = Roles.Staff)]
    [RequestSizeLimit(30_000_000)]
    [ProducesResponseType<DamageCaseDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> ReportLateDamage(Guid id, AddDamageRequest request, CancellationToken ct)
    {
        var result = await inspections.ReportLateDamageAsync(id, request, ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.Error.ToProblem();
    }

    [HttpDelete("{id:guid}/damages/{damageId:guid}")]
    [Authorize(Roles = Roles.Staff)]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveDamage(Guid id, Guid damageId, CancellationToken ct) => Respond(await inspections.RemoveDamageAsync(id, damageId, ct));

    [HttpPost("{id:guid}/damages/{damageId:guid}/photos")]
    [Authorize(Roles = Roles.Staff)]
    [RequestSizeLimit(6_000_000)]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AddPhoto(Guid id, Guid damageId, PhotoRequest request, CancellationToken ct) =>
        Respond(await inspections.AddPhotoAsync(id, damageId, request, ct));

    [HttpGet("{id:guid}/damages/{damageId:guid}/photos/{index:int}")]
    [Produces("image/jpeg", "image/png", "application/json")]
    public async Task<IActionResult> Photo(Guid id, Guid damageId, int index, CancellationToken ct)
    {
        var result = await inspections.GetPhotoAsync(id, damageId, index, ct);
        return result.IsSuccess ? File(result.Value.Content, result.Value.ContentType) : result.Error.ToProblem();
    }

    /// <summary>Completes the inspection. A return is compared with the pickup; every new damage opens a damage case.</summary>
    [HttpPost("{id:guid}/complete")]
    [Authorize(Roles = Roles.Staff)]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Complete(Guid id, CancellationToken ct) => Respond(await inspections.CompleteAsync(id, ct));

    /// <summary>Damages of a return inspection that were not there at pickup, with the suggested cost and their cases.</summary>
    [HttpGet("{id:guid}/new-damages")]
    [ProducesResponseType<NewDamagesDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> NewDamages(Guid id, CancellationToken ct) => Respond(await inspections.GetNewDamagesAsync(id, ct));

    /// <summary>Sends the client a code to confirm the completed report.</summary>
    [HttpPost("{id:guid}/confirmation/otp")]
    [EnableRateLimiting(RateLimitPolicies.Otp)]
    [ProducesResponseType<DocumentOtpSent>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmationOtp(Guid id, ConfirmationOtpRequest request, CancellationToken ct) =>
        Respond(await inspections.RequestConfirmationOtpAsync(id, request, ct));

    [HttpPost("{id:guid}/confirmation/sign")]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmWithOtp(Guid id, ConfirmWithOtpRequest request, CancellationToken ct) =>
        Respond(await inspections.ConfirmWithOtpAsync(id, request, Ip, UserAgent, ct));

    [HttpPost("{id:guid}/confirmation/handwritten")]
    [RequestSizeLimit(3_000_000)]
    [ProducesResponseType<InspectionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmHandwritten(Guid id, ConfirmHandwrittenRequest request, CancellationToken ct) =>
        Respond(await inspections.ConfirmHandwrittenAsync(id, request, Ip, UserAgent, ct));

    [HttpGet("{id:guid}/pdf")]
    [Produces("application/pdf", "application/json")]
    public async Task<IActionResult> Pdf(Guid id, CancellationToken ct)
    {
        var result = await inspections.GetPdfAsync(id, ct);
        return result.IsSuccess ? File(result.Value.Content, "application/pdf", result.Value.FileName) : result.Error.ToProblem();
    }

    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    private string UserAgent => Request.Headers.UserAgent.ToString();

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>Damage cases (mechanic estimates, operator approves / waives) and the company's damage rate card.</summary>
[ApiController]
[Route("api/inspections")]
[Produces("application/json")]
[Authorize(Roles = Roles.Staff)]
public sealed class DamageCasesController(IInspectionApi inspections) : ControllerBase
{
    [HttpGet("damage-cases")]
    [ProducesResponseType<IReadOnlyList<DamageCaseDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] Guid? partnerId, [FromQuery] Guid? bookingId, [FromQuery] DamageCaseStatus? status, CancellationToken ct) =>
        Respond(await inspections.ListCasesAsync(new DamageCaseFilter(partnerId, bookingId, status), ct));

    [HttpGet("damage-cases/{caseId:guid}")]
    [ProducesResponseType<DamageCaseDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid caseId, CancellationToken ct) => Respond(await inspections.GetCaseAsync(caseId, ct));

    /// <summary>Mechanic: repair cost estimate.</summary>
    [HttpPost("damage-cases/{caseId:guid}/estimate")]
    [Authorize(Roles = Roles.Admin + "," + Roles.Mechanic)]
    [ProducesResponseType<DamageCaseDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Estimate(Guid caseId, EstimateRequest request, CancellationToken ct) => Respond(await inspections.EstimateCaseAsync(caseId, request, ct));

    /// <summary>Operator: approves the amount (default: the estimate). It is charged at FinishRental (0 with full insurance).</summary>
    [HttpPost("damage-cases/{caseId:guid}/approve")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<DamageCaseDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Approve(Guid caseId, ApproveRequest request, CancellationToken ct) => Respond(await inspections.ApproveCaseAsync(caseId, request, ct));

    [HttpPost("damage-cases/{caseId:guid}/waive")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<DamageCaseDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Waive(Guid caseId, WaiveRequest request, CancellationToken ct) => Respond(await inspections.WaiveCaseAsync(caseId, request, ct));

    [HttpGet("partners/{partnerId:guid}/damage-rates")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<DamageRateCardDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Rates(Guid partnerId, CancellationToken ct) => Respond(await inspections.GetRateCardAsync(partnerId, ct));

    [HttpPut("partners/{partnerId:guid}/damage-rates")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<DamageRateCardDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateRates(Guid partnerId, DamageRateCardRequest request, CancellationToken ct) =>
        Respond(await inspections.UpdateRateCardAsync(partnerId, request, ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}
