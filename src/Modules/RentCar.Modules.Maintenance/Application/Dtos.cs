using RentCar.Modules.Maintenance.Application.Processes;
using RentCar.Modules.Maintenance.Domain;

namespace RentCar.Modules.Maintenance.Application;

// ---- Requests ----

public sealed record StandardPartRequest(string Name, string? PartNumber, decimal Quantity, decimal UnitPrice);

public sealed record PlanTaskRequest(string Code, string Name, WorkOrderKind Kind, int? IntervalKm, int? IntervalMonths, decimal EstimatedHours, IReadOnlyList<StandardPartRequest>? Parts);

/// <param name="VehicleId">One vehicle; or <paramref name="Make"/> (+ <paramref name="Model"/>); or <paramref name="VehicleClass"/>; or none for the whole fleet.</param>
/// <param name="StartsOn">Counting starts here for a vehicle without service records (default: today).</param>
public sealed record PlanRequest(string Name, Guid? VehicleId, string? Make, string? Model, VehicleClass? VehicleClass, IReadOnlyList<PlanTaskRequest> Tasks,
    DateOnly? StartsOn = null, bool IsActive = true);

public sealed record ServiceRecordRequest(string TaskCode, DateOnly DoneOn, int Mileage, string? Note);

/// <param name="PlanTaskCode">For a planned service / tyre change: the plan task it performs.</param>
public sealed record CreateWorkOrderRequest(
    WorkOrderKind Kind,
    Guid VehicleId,
    string? Title,
    string? Description,
    DateTime? PlannedStart,
    DateTime? PlannedEnd,
    decimal? EstimatedHours,
    string? PlanTaskCode,
    Guid? DamageCaseId = null);

/// <param name="WorkshopId">External workshop; omit for the company's own workshop (then <paramref name="MechanicId"/>).</param>
public sealed record AssignmentRequest(Guid? WorkshopId, Guid? MechanicId, decimal? HourlyRate);

public sealed record DiagnosisRequest(string Diagnosis);

public sealed record PartRequest(string Name, string? PartNumber, decimal Quantity, decimal UnitPrice);

public sealed record WorkReportRequest(decimal LaborHours, string? Notes);

public sealed record CancelRequest(string Reason);

public sealed record WorkshopRequest(string Name, string? ContactPerson, string? Phone, string? Email, string? Address, decimal HourlyRate, string? Specialties, bool IsActive = true);

// ---- Responses ----

public sealed record PlanDto(Guid Id, Guid PartnerId, string Name, Guid? VehicleId, string? Make, string? Model, VehicleClass? VehicleClass, IReadOnlyList<PlanTask> Tasks,
    DateOnly StartsOn, bool IsActive, int Specificity);

public sealed record WorkOrderDto(
    Guid Id,
    string Number,
    WorkOrderKind Kind,
    WorkOrderStatus Status,
    WorkOrderStep CurrentStep,
    string? WaitingFor,
    Guid PartnerId,
    Guid VehicleId,
    string Title,
    string? Description,
    string? PlanTaskCode,
    Guid? DamageCaseId,
    bool IsExternal,
    Guid? WorkshopId,
    string? WorkshopName,
    Guid? MechanicId,
    decimal HourlyRate,
    string? Diagnosis,
    IReadOnlyList<WorkOrderPart> Parts,
    decimal LaborHours,
    string? WorkNotes,
    decimal PartsCost,
    decimal LaborCost,
    decimal TotalCost,
    Guid? QualityInspectionId,
    IReadOnlyList<string> QualityFindings,
    int? MileageAtService,
    IReadOnlyList<AffectedBooking> AffectedBookings,
    DateTime PlannedStart,
    DateTime PlannedEnd,
    double EstimatedDurationHours,
    double? ActualDurationHours,
    DateTime? StartedAt,
    DateTime? ClosedAt,
    string? CancelReason,
    IReadOnlyList<StepEntry> Steps);

public sealed record WorkshopDto(Guid Id, Guid PartnerId, string Name, string? ContactPerson, string? Phone, string? Email, string? Address, decimal HourlyRate, string? Specialties, bool IsActive);

public sealed record ServiceRecordDto(Guid Id, Guid VehicleId, string TaskCode, DateOnly DoneOn, int Mileage, Guid? WorkOrderId, string? Note);

public sealed record VehicleDueDto(Guid VehicleId, string RegistrationNumber, string Vehicle, int Mileage, IReadOnlyList<ServiceDue> Dues);

internal static class MaintenanceMappings
{
    public static PlanDto ToDto(this MaintenancePlan p) => new(p.Id, p.PartnerId, p.Name, p.VehicleId, p.Make, p.Model, p.VehicleClass, p.Tasks, p.StartsOn, p.IsActive, p.Specificity);

    public static WorkOrderDto ToDto(this WorkOrder o, WorkOrderProgress? progress = null) => new(
        o.Id, o.Number, o.Kind, o.Status, o.CurrentStep, progress?.WaitingFor, o.PartnerId, o.VehicleId, o.Title, o.Description, o.PlanTaskCode, o.DamageCaseId,
        o.IsExternal, o.WorkshopId, o.WorkshopName, o.MechanicId, o.HourlyRate, o.Diagnosis, o.Parts, o.LaborHours, o.WorkNotes,
        o.PartsCost, o.LaborCost, o.TotalCost, o.QualityInspectionId, o.QualityFindings, o.MileageAtService, o.AffectedBookings,
        o.PlannedStart, o.PlannedEnd, Math.Round(o.EstimatedDuration.TotalHours, 2), o.ActualDuration is { } d ? Math.Round(d.TotalHours, 2) : null,
        o.StartedAt, o.ClosedAt, o.CancelReason, o.Steps);

    public static WorkshopDto ToDto(this Workshop w) => new(w.Id, w.PartnerId, w.Name, w.ContactPerson, w.Phone, w.Email, w.Address, w.HourlyRate, w.Specialties, w.IsActive);

    public static ServiceRecordDto ToDto(this ServiceRecord r) => new(r.Id, r.VehicleId, r.TaskCode, r.DoneOn, r.Mileage, r.WorkOrderId, r.Note);
}
