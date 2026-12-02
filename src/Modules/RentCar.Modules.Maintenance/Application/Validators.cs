using FluentValidation;

namespace RentCar.Modules.Maintenance.Application;

internal sealed class PlanRequestValidator : AbstractValidator<PlanRequest>
{
    public PlanRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Make).MaximumLength(100);
        RuleFor(x => x.Model).MaximumLength(100);
        RuleFor(x => x.Tasks).NotEmpty();
        RuleForEach(x => x.Tasks).ChildRules(t =>
        {
            t.RuleFor(x => x.Code).NotEmpty().MaximumLength(30).Matches("^[A-Za-z0-9_-]+$");
            t.RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
            t.RuleFor(x => x.Kind).IsInEnum();
            t.RuleFor(x => x.IntervalKm).GreaterThan(0).When(x => x.IntervalKm.HasValue);
            t.RuleFor(x => x.IntervalMonths).InclusiveBetween(1, 240).When(x => x.IntervalMonths.HasValue);
            t.RuleFor(x => x).Must(x => x.IntervalKm.HasValue || x.IntervalMonths.HasValue).WithName("Interval").WithMessage("A task needs a km or a month interval.");
            t.RuleFor(x => x.EstimatedHours).GreaterThanOrEqualTo(0);
            t.RuleForEach(x => x.Parts).ChildRules(p =>
            {
                p.RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
                p.RuleFor(x => x.Quantity).GreaterThan(0);
                p.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0);
            });
        });
    }
}

internal sealed class ServiceRecordRequestValidator : AbstractValidator<ServiceRecordRequest>
{
    public ServiceRecordRequestValidator()
    {
        RuleFor(x => x.TaskCode).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Mileage).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Note).MaximumLength(500);
    }
}

internal sealed class CreateWorkOrderRequestValidator : AbstractValidator<CreateWorkOrderRequest>
{
    public CreateWorkOrderRequestValidator()
    {
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.VehicleId).NotEmpty();
        RuleFor(x => x.Title).MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.EstimatedHours).GreaterThan(0).When(x => x.EstimatedHours.HasValue);
        RuleFor(x => x.PlannedStart).Must(d => d!.Value.Kind == DateTimeKind.Utc).When(x => x.PlannedStart.HasValue).WithMessage("Use UTC times (ISO 8601 with 'Z').");
        RuleFor(x => x.PlannedEnd).Must(d => d!.Value.Kind == DateTimeKind.Utc).When(x => x.PlannedEnd.HasValue).WithMessage("Use UTC times (ISO 8601 with 'Z').");
        RuleFor(x => x.PlannedEnd).GreaterThan(x => x.PlannedStart).When(x => x.PlannedStart.HasValue && x.PlannedEnd.HasValue);
        RuleFor(x => x.Title).NotEmpty().When(x => x.PlanTaskCode is null).WithMessage("A work order without a plan task needs a title.");
    }
}

internal sealed class AssignmentRequestValidator : AbstractValidator<AssignmentRequest>
{
    public AssignmentRequestValidator() => RuleFor(x => x.HourlyRate).GreaterThanOrEqualTo(0).When(x => x.HourlyRate.HasValue);
}

internal sealed class DiagnosisRequestValidator : AbstractValidator<DiagnosisRequest>
{
    public DiagnosisRequestValidator() => RuleFor(x => x.Diagnosis).NotEmpty().MaximumLength(2000);
}

internal sealed class PartRequestValidator : AbstractValidator<PartRequest>
{
    public PartRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.PartNumber).MaximumLength(60);
        RuleFor(x => x.Quantity).GreaterThan(0);
        RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, true);
    }
}

internal sealed class WorkReportRequestValidator : AbstractValidator<WorkReportRequest>
{
    public WorkReportRequestValidator()
    {
        RuleFor(x => x.LaborHours).GreaterThan(0).LessThanOrEqualTo(500);
        RuleFor(x => x.Notes).MaximumLength(2000);
    }
}

internal sealed class CancelRequestValidator : AbstractValidator<CancelRequest>
{
    public CancelRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

internal sealed class WorkshopRequestValidator : AbstractValidator<WorkshopRequest>
{
    public WorkshopRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.HourlyRate).GreaterThanOrEqualTo(0);
    }
}
