using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentCar.Modules.Maintenance.Application;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Maintenance.Api;

/// <summary>Work orders (Template Method: Open → ScheduleWorkshop → Diagnose → ReserveParts → PerformWork → QualityCheck → Close).</summary>
[ApiController]
[Route("api/maintenance/work-orders")]
[Produces("application/json")]
[Authorize(Roles = Roles.Staff)]
public sealed class WorkOrdersController(IMaintenanceApi maintenance) : ControllerBase
{
    /// <summary>Creates a work order and runs it as far as it can go (the car enters service through the mediator).</summary>
    [HttpPost]
    [ProducesResponseType<WorkOrderDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(CreateWorkOrderRequest request, CancellationToken ct)
    {
        var result = await maintenance.CreateWorkOrderAsync(request, ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.Error.ToProblem();
    }

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<WorkOrderDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] Guid? partnerId, [FromQuery] Guid? vehicleId, [FromQuery] WorkOrderStatus? status, [FromQuery] WorkOrderKind? kind,
        [FromQuery] Guid? mechanicId, CancellationToken ct) =>
        Respond(await maintenance.ListWorkOrdersAsync(new WorkOrderFilter(partnerId, vehicleId, status, kind, mechanicId), ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<WorkOrderDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Respond(await maintenance.GetWorkOrderAsync(id, ct));

    /// <summary>Internal workshop (mechanic) or an external one.</summary>
    [HttpPut("{id:guid}/assignment")]
    [ProducesResponseType<WorkOrderDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Assign(Guid id, AssignmentRequest request, CancellationToken ct) => Respond(await maintenance.AssignAsync(id, request, ct));

    [HttpPut("{id:guid}/diagnosis")]
    [ProducesResponseType<WorkOrderDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Diagnose(Guid id, DiagnosisRequest request, CancellationToken ct) => Respond(await maintenance.DiagnoseAsync(id, request, ct));

    [HttpPost("{id:guid}/parts")]
    [ProducesResponseType<WorkOrderDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AddPart(Guid id, PartRequest request, CancellationToken ct) => Respond(await maintenance.AddPartAsync(id, request, ct));

    [HttpDelete("{id:guid}/parts/{index:int}")]
    [ProducesResponseType<WorkOrderDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RemovePart(Guid id, int index, CancellationToken ct) => Respond(await maintenance.RemovePartAsync(id, index, ct));

    /// <summary>The mechanic reports the labour (hours) and what was done.</summary>
    [HttpPut("{id:guid}/work-report")]
    [ProducesResponseType<WorkOrderDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ReportWork(Guid id, WorkReportRequest request, CancellationToken ct) => Respond(await maintenance.ReportWorkAsync(id, request, ct));

    /// <summary>Goes on with the steps (e.g. after the quality-check inspection was completed).</summary>
    [HttpPost("{id:guid}/advance")]
    [ProducesResponseType<WorkOrderDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Advance(Guid id, CancellationToken ct) => Respond(await maintenance.AdvanceAsync(id, ct));

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<WorkOrderDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid id, CancelRequest request, CancellationToken ct) => Respond(await maintenance.CancelAsync(id, request, ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>Maintenance plans, due dates, service history and costs of the vehicles; workshops; the alert job.</summary>
[ApiController]
[Route("api/maintenance")]
[Produces("application/json")]
[Authorize(Roles = Roles.Staff)]
public sealed class MaintenanceController(IMaintenanceApi maintenance) : ControllerBase
{
    [HttpGet("plans")]
    [ProducesResponseType<IReadOnlyList<PlanDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Plans([FromQuery] Guid? partnerId, CancellationToken ct) => Respond(await maintenance.ListPlansAsync(partnerId, ct));

    /// <summary>A plan for one vehicle, a make / model, a class, or the whole fleet: tasks at X km OR Y months.</summary>
    [HttpPost("partners/{partnerId:guid}/plans")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<PlanDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreatePlan(Guid partnerId, PlanRequest request, CancellationToken ct) => Created(await maintenance.CreatePlanAsync(partnerId, request, ct));

    [HttpPut("plans/{planId:guid}")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<PlanDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePlan(Guid planId, PlanRequest request, CancellationToken ct) => Respond(await maintenance.UpdatePlanAsync(planId, request, ct));

    /// <summary>Vehicles with a task due soon or overdue.</summary>
    [HttpGet("due")]
    [ProducesResponseType<IReadOnlyList<VehicleDueDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Due([FromQuery] Guid? partnerId, CancellationToken ct) => Respond(await maintenance.ListDueAsync(partnerId, ct));

    [HttpGet("vehicles/{vehicleId:guid}/due")]
    [ProducesResponseType<VehicleDueDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> VehicleDue(Guid vehicleId, CancellationToken ct) => Respond(await maintenance.GetVehicleDuesAsync(vehicleId, ct));

    /// <summary>A service done elsewhere: the starting point of the next due date.</summary>
    [HttpPost("vehicles/{vehicleId:guid}/service-records")]
    [ProducesResponseType<ServiceRecordDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> RecordService(Guid vehicleId, ServiceRecordRequest request, CancellationToken ct) => Created(await maintenance.RecordServiceAsync(vehicleId, request, ct));

    /// <summary>Cost history and the "maintenance cost / revenue" indicator (default: the last 12 months).</summary>
    [HttpGet("vehicles/{vehicleId:guid}/costs")]
    [ProducesResponseType<VehicleCostReport>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Costs(Guid vehicleId, [FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct) =>
        Respond(await maintenance.GetCostsAsync(vehicleId, from?.ToUniversalTime(), to?.ToUniversalTime(), ct));

    [HttpGet("workshops")]
    [ProducesResponseType<IReadOnlyList<WorkshopDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Workshops([FromQuery] Guid? partnerId, CancellationToken ct) => Respond(await maintenance.ListWorkshopsAsync(partnerId, ct));

    [HttpPost("partners/{partnerId:guid}/workshops")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<WorkshopDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateWorkshop(Guid partnerId, WorkshopRequest request, CancellationToken ct) => Created(await maintenance.CreateWorkshopAsync(partnerId, request, ct));

    [HttpPut("workshops/{workshopId:guid}")]
    [Authorize(Roles = Roles.AdminOrOperator)]
    [ProducesResponseType<WorkshopDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateWorkshop(Guid workshopId, WorkshopRequest request, CancellationToken ct) => Respond(await maintenance.UpdateWorkshopAsync(workshopId, request, ct));

    /// <summary>Runs the alert job now (due services, expiring documents, expired RCA / ITP). Admin.</summary>
    [HttpPost("alerts/run")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<AlertRunResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RunAlerts(CancellationToken ct) => Respond(await maintenance.RunAlertsAsync(ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();

    private IActionResult Created<T>(Result<T> result) => result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.Error.ToProblem();
}
