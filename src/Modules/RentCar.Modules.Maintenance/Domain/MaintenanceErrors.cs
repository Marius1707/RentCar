using RentCar.Shared.Results;

namespace RentCar.Modules.Maintenance.Domain;

public static class MaintenanceErrors
{
    public static Error WorkOrderNotFound(Guid id) => Error.NotFound("Maintenance.WorkOrderNotFound", $"Work order '{id}' was not found.");

    public static Error PlanNotFound(Guid id) => Error.NotFound("Maintenance.PlanNotFound", $"Maintenance plan '{id}' was not found.");

    public static Error WorkshopNotFound(Guid id) => Error.NotFound("Maintenance.WorkshopNotFound", $"Workshop '{id}' was not found.");

    public static Error VehicleNotFound(Guid id) => Error.NotFound("Maintenance.VehicleNotFound", $"Vehicle '{id}' was not found.");

    public static Error PartnerNotFound(Guid id) => Error.NotFound("Maintenance.PartnerNotFound", $"Partner '{id}' was not found.");

    public static Error InvalidPlan(string message) => Error.Validation("Maintenance.InvalidPlan", message);

    public static Error TaskNotInPlan(string code) => Error.Validation("Maintenance.TaskNotInPlan", $"No maintenance plan of the vehicle has task '{code}'.");

    public static Error NotEditable(WorkOrderStatus status) => Error.Conflict("Maintenance.NotEditable", $"The work order is {status}.");

    public static Error StepAlreadyDone(WorkOrderStep step) => Error.Conflict("Maintenance.StepAlreadyDone", $"Step {step} is already done; it cannot be changed.");

    public static Error InvalidAmount(string what) => Error.Validation("Maintenance.InvalidAmount", $"{what} must be greater than zero.");

    public static Error PartNotFound(int index) => Error.NotFound("Maintenance.PartNotFound", $"Part {index} does not exist.");

    public static Error QualityCheckFailed(IEnumerable<string> items) =>
        new("Maintenance.QualityCheckFailed", "The quality check found problems; the work is reopened.", ErrorType.Conflict,
            new Dictionary<string, string[]> { ["failedItems"] = items.ToArray() });

    public static Error WorkshopInactive => Error.Conflict("Maintenance.WorkshopInactive", "The workshop is not active.");

    public static Error Forbidden => Error.Forbidden("Maintenance.Forbidden", "You are not allowed to perform this action.");
}
