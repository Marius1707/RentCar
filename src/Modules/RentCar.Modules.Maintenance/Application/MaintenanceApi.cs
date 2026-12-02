using FluentValidation;
using RentCar.Modules.Maintenance.Application.Processes;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Maintenance.Application;

/// <summary>Maintenance API. Controllers get it through <see cref="TenantMaintenanceApiProxy"/>.</summary>
public interface IMaintenanceApi
{
    Task<Guid?> VehiclePartnerAsync(Guid vehicleId, CancellationToken ct = default);

    Task<Guid?> WorkOrderPartnerAsync(Guid workOrderId, CancellationToken ct = default);

    Task<Guid?> PlanPartnerAsync(Guid planId, CancellationToken ct = default);

    Task<Guid?> WorkshopPartnerAsync(Guid workshopId, CancellationToken ct = default);

    // Plans and due dates
    Task<Result<IReadOnlyList<PlanDto>>> ListPlansAsync(Guid? partnerId, CancellationToken ct = default);

    Task<Result<PlanDto>> CreatePlanAsync(Guid partnerId, PlanRequest request, CancellationToken ct = default);

    Task<Result<PlanDto>> UpdatePlanAsync(Guid planId, PlanRequest request, CancellationToken ct = default);

    Task<Result<VehicleDueDto>> GetVehicleDuesAsync(Guid vehicleId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<VehicleDueDto>>> ListDueAsync(Guid? partnerId, CancellationToken ct = default);

    Task<Result<ServiceRecordDto>> RecordServiceAsync(Guid vehicleId, ServiceRecordRequest request, CancellationToken ct = default);

    // Work orders
    Task<Result<WorkOrderDto>> CreateWorkOrderAsync(CreateWorkOrderRequest request, CancellationToken ct = default);

    Task<Result<IReadOnlyList<WorkOrderDto>>> ListWorkOrdersAsync(WorkOrderFilter filter, CancellationToken ct = default);

    Task<Result<WorkOrderDto>> GetWorkOrderAsync(Guid id, CancellationToken ct = default);

    Task<Result<WorkOrderDto>> AssignAsync(Guid id, AssignmentRequest request, CancellationToken ct = default);

    Task<Result<WorkOrderDto>> DiagnoseAsync(Guid id, DiagnosisRequest request, CancellationToken ct = default);

    Task<Result<WorkOrderDto>> AddPartAsync(Guid id, PartRequest request, CancellationToken ct = default);

    Task<Result<WorkOrderDto>> RemovePartAsync(Guid id, int index, CancellationToken ct = default);

    Task<Result<WorkOrderDto>> ReportWorkAsync(Guid id, WorkReportRequest request, CancellationToken ct = default);

    Task<Result<WorkOrderDto>> AdvanceAsync(Guid id, CancellationToken ct = default);

    Task<Result<WorkOrderDto>> CancelAsync(Guid id, CancelRequest request, CancellationToken ct = default);

    // Workshops
    Task<Result<IReadOnlyList<WorkshopDto>>> ListWorkshopsAsync(Guid? partnerId, CancellationToken ct = default);

    Task<Result<WorkshopDto>> CreateWorkshopAsync(Guid partnerId, WorkshopRequest request, CancellationToken ct = default);

    Task<Result<WorkshopDto>> UpdateWorkshopAsync(Guid workshopId, WorkshopRequest request, CancellationToken ct = default);

    // Costs, alerts
    Task<Result<VehicleCostReport>> GetCostsAsync(Guid vehicleId, DateTime? fromUtc, DateTime? toUtc, CancellationToken ct = default);

    Task<Result<AlertRunResult>> RunAlertsAsync(CancellationToken ct = default);
}

internal sealed class MaintenanceApi(
    IMaintenanceRepository repository,
    PlanService plans,
    WorkOrderService workOrders,
    WorkshopService workshops,
    CostService costs,
    AlertService alerts,
    IFleetDirectory fleet,
    IServiceProvider validators) : IMaintenanceApi
{
    public async Task<Guid?> VehiclePartnerAsync(Guid vehicleId, CancellationToken ct = default) => (await fleet.GetVehicleAsync(vehicleId, ct))?.PartnerId;

    public async Task<Guid?> WorkOrderPartnerAsync(Guid workOrderId, CancellationToken ct = default) => (await repository.GetWorkOrderAsync(workOrderId, ct))?.PartnerId;

    public async Task<Guid?> PlanPartnerAsync(Guid planId, CancellationToken ct = default) => (await repository.GetPlanAsync(planId, ct))?.PartnerId;

    public async Task<Guid?> WorkshopPartnerAsync(Guid workshopId, CancellationToken ct = default) => (await repository.GetWorkshopAsync(workshopId, ct))?.PartnerId;

    public async Task<Result<IReadOnlyList<PlanDto>>> ListPlansAsync(Guid? partnerId, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<PlanDto>>((await repository.ListPlansAsync(partnerId, ct)).Select(p => p.ToDto()).ToList());

    public async Task<Result<PlanDto>> CreatePlanAsync(Guid partnerId, PlanRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await plans.CreateAsync(partnerId, request, ct), p => p.ToDto());

    public async Task<Result<PlanDto>> UpdatePlanAsync(Guid planId, PlanRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await plans.UpdateAsync(planId, request, ct), p => p.ToDto());

    public async Task<Result<VehicleDueDto>> GetVehicleDuesAsync(Guid vehicleId, CancellationToken ct = default)
    {
        var vehicle = await fleet.GetVehicleAsync(vehicleId, ct);
        if (vehicle is null) return MaintenanceErrors.VehicleNotFound(vehicleId);
        return Due(vehicle, await plans.ComputeDuesAsync(vehicle, ct));
    }

    /// <summary>Vehicles with a task due soon or overdue.</summary>
    public async Task<Result<IReadOnlyList<VehicleDueDto>>> ListDueAsync(Guid? partnerId, CancellationToken ct = default)
    {
        var result = new List<VehicleDueDto>();
        foreach (var vehicle in (await fleet.ListAllVehiclesAsync(ct)).Where(v => partnerId is null || v.PartnerId == partnerId))
        {
            var dues = (await plans.ComputeDuesAsync(vehicle, ct)).Where(d => d.Status != DueStatus.Ok).ToList();
            if (dues.Count > 0) result.Add(Due(vehicle, dues));
        }

        return result;
    }

    public async Task<Result<ServiceRecordDto>> RecordServiceAsync(Guid vehicleId, ServiceRecordRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await plans.RecordAsync(vehicleId, request, ct), r => r.ToDto());

    public async Task<Result<WorkOrderDto>> CreateWorkOrderAsync(CreateWorkOrderRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await workOrders.CreateAsync(request, ct), x => x.Order.ToDto(x.Progress));

    public async Task<Result<IReadOnlyList<WorkOrderDto>>> ListWorkOrdersAsync(WorkOrderFilter filter, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<WorkOrderDto>>((await repository.ListWorkOrdersAsync(filter, ct)).Select(o => o.ToDto()).ToList());

    public async Task<Result<WorkOrderDto>> GetWorkOrderAsync(Guid id, CancellationToken ct = default) =>
        await repository.GetWorkOrderAsync(id, ct) is { } order ? order.ToDto() : MaintenanceErrors.WorkOrderNotFound(id);

    public async Task<Result<WorkOrderDto>> AssignAsync(Guid id, AssignmentRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await workOrders.AssignAsync(id, request, ct), Dto);

    public async Task<Result<WorkOrderDto>> DiagnoseAsync(Guid id, DiagnosisRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await workOrders.DiagnoseAsync(id, request, ct), Dto);

    public async Task<Result<WorkOrderDto>> AddPartAsync(Guid id, PartRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await workOrders.AddPartAsync(id, request, ct), Dto);

    public async Task<Result<WorkOrderDto>> RemovePartAsync(Guid id, int index, CancellationToken ct = default) => Map(await workOrders.RemovePartAsync(id, index, ct), Dto);

    public async Task<Result<WorkOrderDto>> ReportWorkAsync(Guid id, WorkReportRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await workOrders.ReportWorkAsync(id, request, ct), Dto);

    public async Task<Result<WorkOrderDto>> AdvanceAsync(Guid id, CancellationToken ct = default) => Map(await workOrders.AdvanceAsync(id, ct), Dto);

    public async Task<Result<WorkOrderDto>> CancelAsync(Guid id, CancelRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await workOrders.CancelAsync(id, request, ct), o => o.ToDto());

    public async Task<Result<IReadOnlyList<WorkshopDto>>> ListWorkshopsAsync(Guid? partnerId, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<WorkshopDto>>((await repository.ListWorkshopsAsync(partnerId, ct)).Select(w => w.ToDto()).ToList());

    public async Task<Result<WorkshopDto>> CreateWorkshopAsync(Guid partnerId, WorkshopRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Map(await workshops.SaveAsync(partnerId, null, request, ct), w => w.ToDto());

    public async Task<Result<WorkshopDto>> UpdateWorkshopAsync(Guid workshopId, WorkshopRequest request, CancellationToken ct = default)
    {
        if (await ValidateAsync(request, ct) is { } error) return error;
        var workshop = await repository.GetWorkshopAsync(workshopId, ct);
        if (workshop is null) return MaintenanceErrors.WorkshopNotFound(workshopId);
        return Map(await workshops.SaveAsync(workshop.PartnerId, workshopId, request, ct), w => w.ToDto());
    }

    public async Task<Result<VehicleCostReport>> GetCostsAsync(Guid vehicleId, DateTime? fromUtc, DateTime? toUtc, CancellationToken ct = default) =>
        await costs.GetAsync(vehicleId, fromUtc, toUtc, ct);

    public Task<Result<AlertRunResult>> RunAlertsAsync(CancellationToken ct = default) => alerts.RunAsync(ct);

    private static WorkOrderDto Dto((WorkOrder Order, WorkOrderProgress Progress) x) => x.Order.ToDto(x.Progress);

    private static VehicleDueDto Due(FleetVehicleInfo v, IReadOnlyList<ServiceDue> dues) => new(v.VehicleId, v.RegistrationNumber, $"{v.Make} {v.Model}", v.Mileage, dues);

    private static Result<TOut> Map<TIn, TOut>(Result<TIn> result, Func<TIn, TOut> map) => result.IsSuccess ? map(result.Value) : result.Error;

    private async Task<Error?> ValidateAsync<T>(T request, CancellationToken ct) =>
        validators.GetService(typeof(IValidator<T>)) is IValidator<T> validator ? await validator.ValidateToErrorAsync(request, ct) : null;
}

/// <summary>
/// PROXY (spec §12, #9) — multi-tenant protection, as in the other modules: staff only see their company's vehicles,
/// plans, work orders and workshops (others → 404). Mechanics work on the orders; plans, workshops and cancelling
/// are for operators and the admin; running the alert job by hand is for the admin. Clients have no access.
/// </summary>
internal sealed class TenantMaintenanceApiProxy(IMaintenanceApi inner, ICurrentUser user) : IMaintenanceApi
{
    private static readonly UserRole[] Staff = [UserRole.Admin, UserRole.Operator, UserRole.Mechanic];
    private static readonly UserRole[] Managers = [UserRole.Admin, UserRole.Operator];

    public Task<Guid?> VehiclePartnerAsync(Guid vehicleId, CancellationToken ct = default) => inner.VehiclePartnerAsync(vehicleId, ct);

    public Task<Guid?> WorkOrderPartnerAsync(Guid workOrderId, CancellationToken ct = default) => inner.WorkOrderPartnerAsync(workOrderId, ct);

    public Task<Guid?> PlanPartnerAsync(Guid planId, CancellationToken ct = default) => inner.PlanPartnerAsync(planId, ct);

    public Task<Guid?> WorkshopPartnerAsync(Guid workshopId, CancellationToken ct = default) => inner.WorkshopPartnerAsync(workshopId, ct);

    public Task<Result<IReadOnlyList<PlanDto>>> ListPlansAsync(Guid? partnerId, CancellationToken ct = default) =>
        Scoped(partnerId, Staff, scoped => inner.ListPlansAsync(scoped, ct));

    public Task<Result<PlanDto>> CreatePlanAsync(Guid partnerId, PlanRequest request, CancellationToken ct = default) =>
        Guard(Task.FromResult<Guid?>(partnerId), Managers, MaintenanceErrors.PartnerNotFound(partnerId), () => inner.CreatePlanAsync(partnerId, request, ct));

    public Task<Result<PlanDto>> UpdatePlanAsync(Guid planId, PlanRequest request, CancellationToken ct = default) =>
        Guard(inner.PlanPartnerAsync(planId, ct), Managers, MaintenanceErrors.PlanNotFound(planId), () => inner.UpdatePlanAsync(planId, request, ct));

    public Task<Result<VehicleDueDto>> GetVehicleDuesAsync(Guid vehicleId, CancellationToken ct = default) =>
        Guard(inner.VehiclePartnerAsync(vehicleId, ct), Staff, MaintenanceErrors.VehicleNotFound(vehicleId), () => inner.GetVehicleDuesAsync(vehicleId, ct));

    public Task<Result<IReadOnlyList<VehicleDueDto>>> ListDueAsync(Guid? partnerId, CancellationToken ct = default) =>
        Scoped(partnerId, Staff, scoped => inner.ListDueAsync(scoped, ct));

    public Task<Result<ServiceRecordDto>> RecordServiceAsync(Guid vehicleId, ServiceRecordRequest request, CancellationToken ct = default) =>
        Guard(inner.VehiclePartnerAsync(vehicleId, ct), Staff, MaintenanceErrors.VehicleNotFound(vehicleId), () => inner.RecordServiceAsync(vehicleId, request, ct));

    public Task<Result<WorkOrderDto>> CreateWorkOrderAsync(CreateWorkOrderRequest request, CancellationToken ct = default) =>
        Guard(inner.VehiclePartnerAsync(request.VehicleId, ct), Staff, MaintenanceErrors.VehicleNotFound(request.VehicleId), () => inner.CreateWorkOrderAsync(request, ct));

    public Task<Result<IReadOnlyList<WorkOrderDto>>> ListWorkOrdersAsync(WorkOrderFilter filter, CancellationToken ct = default) =>
        Scoped(filter.PartnerId, Staff, scoped => inner.ListWorkOrdersAsync(filter with { PartnerId = scoped }, ct));

    public Task<Result<WorkOrderDto>> GetWorkOrderAsync(Guid id, CancellationToken ct = default) => Order(id, Staff, () => inner.GetWorkOrderAsync(id, ct), ct);

    public Task<Result<WorkOrderDto>> AssignAsync(Guid id, AssignmentRequest request, CancellationToken ct = default) => Order(id, Staff, () => inner.AssignAsync(id, request, ct), ct);

    public Task<Result<WorkOrderDto>> DiagnoseAsync(Guid id, DiagnosisRequest request, CancellationToken ct = default) => Order(id, Staff, () => inner.DiagnoseAsync(id, request, ct), ct);

    public Task<Result<WorkOrderDto>> AddPartAsync(Guid id, PartRequest request, CancellationToken ct = default) => Order(id, Staff, () => inner.AddPartAsync(id, request, ct), ct);

    public Task<Result<WorkOrderDto>> RemovePartAsync(Guid id, int index, CancellationToken ct = default) => Order(id, Staff, () => inner.RemovePartAsync(id, index, ct), ct);

    public Task<Result<WorkOrderDto>> ReportWorkAsync(Guid id, WorkReportRequest request, CancellationToken ct = default) => Order(id, Staff, () => inner.ReportWorkAsync(id, request, ct), ct);

    public Task<Result<WorkOrderDto>> AdvanceAsync(Guid id, CancellationToken ct = default) => Order(id, Staff, () => inner.AdvanceAsync(id, ct), ct);

    public Task<Result<WorkOrderDto>> CancelAsync(Guid id, CancelRequest request, CancellationToken ct = default) => Order(id, Managers, () => inner.CancelAsync(id, request, ct), ct);

    public Task<Result<IReadOnlyList<WorkshopDto>>> ListWorkshopsAsync(Guid? partnerId, CancellationToken ct = default) =>
        Scoped(partnerId, Staff, scoped => inner.ListWorkshopsAsync(scoped, ct));

    public Task<Result<WorkshopDto>> CreateWorkshopAsync(Guid partnerId, WorkshopRequest request, CancellationToken ct = default) =>
        Guard(Task.FromResult<Guid?>(partnerId), Managers, MaintenanceErrors.PartnerNotFound(partnerId), () => inner.CreateWorkshopAsync(partnerId, request, ct));

    public Task<Result<WorkshopDto>> UpdateWorkshopAsync(Guid workshopId, WorkshopRequest request, CancellationToken ct = default) =>
        Guard(inner.WorkshopPartnerAsync(workshopId, ct), Managers, MaintenanceErrors.WorkshopNotFound(workshopId), () => inner.UpdateWorkshopAsync(workshopId, request, ct));

    public Task<Result<VehicleCostReport>> GetCostsAsync(Guid vehicleId, DateTime? fromUtc, DateTime? toUtc, CancellationToken ct = default) =>
        Guard(inner.VehiclePartnerAsync(vehicleId, ct), Staff, MaintenanceErrors.VehicleNotFound(vehicleId), () => inner.GetCostsAsync(vehicleId, fromUtc, toUtc, ct));

    public Task<Result<AlertRunResult>> RunAlertsAsync(CancellationToken ct = default) =>
        user.IsAdmin() ? inner.RunAlertsAsync(ct) : Task.FromResult<Result<AlertRunResult>>(MaintenanceErrors.Forbidden);

    private Task<Result<T>> Order<T>(Guid id, UserRole[] roles, Func<Task<Result<T>>> action, CancellationToken ct) =>
        Guard(inner.WorkOrderPartnerAsync(id, ct), roles, MaintenanceErrors.WorkOrderNotFound(id), action);

    /// <summary>Role first (403), then the owner company (another company's or unknown → 404).</summary>
    private async Task<Result<T>> Guard<T>(Task<Guid?> partner, UserRole[] roles, Error notFound, Func<Task<Result<T>>> action)
    {
        if (!user.IsInRole(roles)) return MaintenanceErrors.Forbidden;
        var partnerId = await partner;
        return partnerId is { } id && user.CanAccessPartner(id) ? await action() : notFound;
    }

    /// <summary>Lists: the admin keeps its filter, staff always see their own company.</summary>
    private Task<Result<T>> Scoped<T>(Guid? requested, UserRole[] roles, Func<Guid?, Task<Result<T>>> action)
    {
        if (!user.IsInRole(roles)) return Task.FromResult<Result<T>>(MaintenanceErrors.Forbidden);
        if (user.IsAdmin()) return action(requested);
        return user.PartnerId is { } own ? action(own) : Task.FromResult<Result<T>>(MaintenanceErrors.Forbidden);
    }
}
