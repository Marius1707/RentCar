using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Inspections.Domain;

/// <summary>
/// Damage costs of a company (configurable): base cost per damage type × factor per component × factor per severity.
/// Used by the estimation visitor to suggest a cost; the mechanic decides the estimate.
/// </summary>
public sealed class DamageRateCard : AggregateRoot
{
    public static readonly IReadOnlyDictionary<DamageType, decimal> DefaultBaseCosts = new Dictionary<DamageType, decimal>
    {
        [DamageType.Scratch] = 300m,
        [DamageType.Dent] = 800m,
        [DamageType.Crack] = 1500m,
        [DamageType.Missing] = 1000m
    };

    public static readonly IReadOnlyDictionary<VehicleComponent, decimal> DefaultComponentFactors = new Dictionary<VehicleComponent, decimal>
    {
        [VehicleComponent.Windshield] = 1.5m,
        [VehicleComponent.Hood] = 1.3m,
        [VehicleComponent.RoofPanel] = 1.4m,
        [VehicleComponent.Sunroof] = 1.6m,
        [VehicleComponent.FrontDoor] = 1.2m,
        [VehicleComponent.RearDoor] = 1.2m,
        [VehicleComponent.Trunk] = 1.2m,
        [VehicleComponent.Headlight] = 1.1m,
        [VehicleComponent.Taillight] = 0.9m,
        [VehicleComponent.Mirror] = 0.6m,
        [VehicleComponent.FrontRim] = 0.8m,
        [VehicleComponent.RearRim] = 0.8m,
        [VehicleComponent.FrontTyre] = 0.6m,
        [VehicleComponent.RearTyre] = 0.6m,
        [VehicleComponent.LicensePlate] = 0.3m,
        [VehicleComponent.Antenna] = 0.3m,
        [VehicleComponent.Carpet] = 0.4m,
        [VehicleComponent.Headliner] = 0.6m,
        [VehicleComponent.Dashboard] = 1.3m
    };

    /// <summary>Severity 1 … 5.</summary>
    public static readonly IReadOnlyList<decimal> DefaultSeverityFactors = [0.5m, 0.8m, 1.0m, 1.6m, 2.5m];

    private DamageRateCard()
    {
        // EF Core
    }

    private DamageRateCard(Guid partnerId)
    {
        PartnerId = partnerId;
    }

    public Guid PartnerId { get; private set; }

    public string Currency { get; private set; } = "MDL";

    public IReadOnlyDictionary<DamageType, decimal> BaseCosts { get; private set; } = DefaultBaseCosts;

    /// <summary>Components not listed have factor 1.</summary>
    public IReadOnlyDictionary<VehicleComponent, decimal> ComponentFactors { get; private set; } = DefaultComponentFactors;

    public IReadOnlyList<decimal> SeverityFactors { get; private set; } = DefaultSeverityFactors;

    public static DamageRateCard CreateDefault(Guid partnerId) => new(partnerId);

    public Result Update(string currency, IReadOnlyDictionary<DamageType, decimal> baseCosts, IReadOnlyDictionary<VehicleComponent, decimal> componentFactors,
        IReadOnlyList<decimal> severityFactors)
    {
        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3) return Error.Validation("Inspections.InvalidRates", "The currency has 3 letters.");
        if (Enum.GetValues<DamageType>().Any(t => !baseCosts.ContainsKey(t))) return Error.Validation("Inspections.InvalidRates", "Every damage type needs a base cost.");
        if (baseCosts.Values.Any(v => v < 0) || componentFactors.Values.Any(v => v < 0) || severityFactors.Any(v => v < 0))
            return Error.Validation("Inspections.InvalidRates", "Costs and factors cannot be negative.");
        if (severityFactors.Count != 5) return Error.Validation("Inspections.InvalidRates", "There are 5 severity factors (severity 1 … 5).");

        Currency = currency.Trim().ToUpperInvariant();
        BaseCosts = new Dictionary<DamageType, decimal>(baseCosts);
        ComponentFactors = new Dictionary<VehicleComponent, decimal>(componentFactors);
        SeverityFactors = severityFactors.ToList();
        return Result.Success();
    }

    public decimal Estimate(DamageType type, VehicleComponent component, int severity) =>
        Math.Round(
            BaseCosts.GetValueOrDefault(type) * ComponentFactors.GetValueOrDefault(component, 1m) * SeverityFactors[Math.Clamp(severity, 1, 5) - 1],
            2, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Case of a new damage found at return (spec §7): Open → Estimated (mechanic) → Approved (operator) → Charged / Waived.
/// The approved amount reaches Booking's FinishRental and is taken from the deposit; with the FullInsurance extra
/// the client pays nothing (the case ends Waived).
/// </summary>
public sealed class DamageCase : AggregateRoot
{
    private DamageCase()
    {
        // EF Core
    }

    private DamageCase(Inspection inspection, Damage damage, decimal suggestedCost, string currency, bool coveredByInsurance, bool isLate, DateTime utcNow)
    {
        IsLate = isLate;
        PartnerId = inspection.PartnerId;
        VehicleId = inspection.VehicleId;
        BookingId = inspection.BookingId;
        CustomerId = inspection.CustomerId;
        InspectionId = inspection.Id;
        DamageId = damage.Id;
        Description = $"{damage.Zone}/{damage.Component}: {damage.Type} {damage.Severity}/5 – {damage.Description}";
        Severity = damage.Severity;
        SuggestedCost = suggestedCost;
        Currency = currency;
        CoveredByInsurance = coveredByInsurance;
        OpenedAt = utcNow;
        Status = DamageCaseStatus.Open;
        Raise(new DamageCaseOpenedIntegrationEvent(Id, PartnerId, VehicleId, BookingId, Description, Severity, SuggestedCost, Currency, isLate, utcNow, CustomerId));
    }

    public Guid PartnerId { get; private set; }

    public Guid VehicleId { get; private set; }

    public Guid? BookingId { get; private set; }

    public Guid? CustomerId { get; private set; }

    public Guid InspectionId { get; private set; }

    public Guid DamageId { get; private set; }

    public string Description { get; private set; } = null!;

    public int Severity { get; private set; }

    public DamageCaseStatus Status { get; private set; }

    /// <summary>From the company's rate card (estimation visitor).</summary>
    public decimal SuggestedCost { get; private set; }

    public string Currency { get; private set; } = "MDL";

    /// <summary>The booking has the FullInsurance extra: the client pays nothing.</summary>
    public bool CoveredByInsurance { get; private set; }

    public DateTime OpenedAt { get; private set; }

    public decimal? EstimatedCost { get; private set; }

    public string? EstimateNote { get; private set; }

    /// <summary>Breakdown of the mechanic's estimate (optional): parts and labour.</summary>
    public decimal? EstimatedPartsCost { get; private set; }

    public decimal? EstimatedLaborCost { get; private set; }

    public Guid? EstimatedBy { get; private set; }

    public DateTime? EstimatedAt { get; private set; }

    /// <summary>Repair cost the operator approved.</summary>
    public decimal? ApprovedAmount { get; private set; }

    public Guid? ApprovedBy { get; private set; }

    public DateTime? ApprovedAt { get; private set; }

    /// <summary>What the client pays: approved amount, or 0 if covered by insurance / waived.</summary>
    public decimal ClientCharge { get; private set; }

    public string? WaiveReason { get; private set; }

    public DateTime? ClosedAt { get; private set; }

    /// <summary>Reported after the booking was closed: the deposit is gone, an approved charge is invoiced separately (Payments).</summary>
    public bool IsLate { get; private set; }

    /// <summary>Approved, charged or waived — FinishRental can go on.</summary>
    public bool IsDecided => Status is DamageCaseStatus.Approved or DamageCaseStatus.Charged or DamageCaseStatus.Waived;

    public static DamageCase Open(Inspection inspection, Damage damage, decimal suggestedCost, string currency, bool coveredByInsurance, DateTime utcNow) =>
        new(inspection, damage, suggestedCost, currency, coveredByInsurance, isLate: false, utcNow);

    /// <summary>A damage found after the booking was closed (e.g. while cleaning the car).</summary>
    public static DamageCase OpenLate(Inspection inspection, Damage damage, decimal suggestedCost, string currency, bool coveredByInsurance, DateTime utcNow) =>
        new(inspection, damage, suggestedCost, currency, coveredByInsurance, isLate: true, utcNow);

    /// <summary>Mechanic's estimate (can be revised until the operator approves).</summary>
    public Result Estimate(decimal amount, string? note, Guid? mechanicId, DateTime utcNow, decimal? partsCost = null, decimal? laborCost = null)
    {
        if (Status is not (DamageCaseStatus.Open or DamageCaseStatus.Estimated)) return InspectionErrors.CaseTransition(Status, "estimate");
        if (amount < 0 || partsCost < 0 || laborCost < 0) return InspectionErrors.InvalidAmount;
        if ((partsCost.HasValue || laborCost.HasValue) && Money((partsCost ?? 0) + (laborCost ?? 0)) != Money(amount)) return InspectionErrors.InvalidAmount;

        (EstimatedPartsCost, EstimatedLaborCost) = partsCost.HasValue || laborCost.HasValue
            ? (Money(partsCost ?? 0), Money(laborCost ?? 0))
            : ((decimal?)null, (decimal?)null);

        EstimatedCost = Money(amount);
        EstimateNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        EstimatedBy = mechanicId;
        EstimatedAt = utcNow;
        Status = DamageCaseStatus.Estimated;
        Raise(new DamageCaseEstimatedIntegrationEvent(Id, PartnerId, VehicleId, Description, EstimatedCost.Value, Currency, utcNow));
        return Result.Success();
    }

    /// <summary>Operator's approval of the estimate (or of another amount).</summary>
    public Result Approve(decimal? amount, Guid? operatorId, DateTime utcNow)
    {
        if (Status != DamageCaseStatus.Estimated) return InspectionErrors.CaseTransition(Status, "approve");
        var approved = amount ?? EstimatedCost ?? 0m;
        if (approved < 0) return InspectionErrors.InvalidAmount;

        ApprovedAmount = Money(approved);
        ApprovedBy = operatorId;
        ApprovedAt = utcNow;
        ClientCharge = CoveredByInsurance ? 0m : ApprovedAmount.Value;
        Status = DamageCaseStatus.Approved;

        // Maintenance: the repair work order (outbox).
        Raise(new DamageCaseApprovedIntegrationEvent(Id, PartnerId, VehicleId, BookingId, Description, Severity, ApprovedAmount.Value, Currency, utcNow));

        if (IsLate)
        {
            // The booking is closed: no FinishRental will charge it. Payments issues a separate invoice now.
            if (ClientCharge > 0 && BookingId is { } bookingId && CustomerId is { } customerId)
            {
                Raise(new LateDamageChargeApprovedIntegrationEvent(Id, bookingId, PartnerId, customerId, Description, ClientCharge, Currency, utcNow));
            }

            return MarkSettled(utcNow);
        }

        return Result.Success();
    }

    public Result Waive(string reason, Guid? operatorId, DateTime utcNow)
    {
        if (Status is DamageCaseStatus.Charged or DamageCaseStatus.Waived) return InspectionErrors.CaseTransition(Status, "waive");

        WaiveReason = reason.Trim();
        ApprovedBy ??= operatorId;
        ClientCharge = 0m;
        ClosedAt = utcNow;
        Status = DamageCaseStatus.Waived;
        RaiseClosed(utcNow);
        return Result.Success();
    }

    /// <summary>The booking was closed with this charge. Insurance-covered (0) cases end Waived. Repeated delivery: no-op.</summary>
    public Result MarkSettled(DateTime utcNow)
    {
        if (Status is DamageCaseStatus.Charged or DamageCaseStatus.Waived) return Result.Success();
        if (Status != DamageCaseStatus.Approved) return InspectionErrors.CaseTransition(Status, "settle");

        ClosedAt = utcNow;
        if (ClientCharge > 0)
        {
            Status = DamageCaseStatus.Charged;
        }
        else
        {
            Status = DamageCaseStatus.Waived;
            WaiveReason ??= CoveredByInsurance ? "Acoperit de asigurarea extinsă (FullInsurance)" : "Suma aprobată 0";
        }

        RaiseClosed(utcNow);
        return Result.Success();
    }

    /// <summary>Reporting (damages per client / vehicle, what was recovered): through the outbox.</summary>
    private void RaiseClosed(DateTime utcNow) =>
        Raise(new DamageCaseClosedIntegrationEvent(Id, PartnerId, VehicleId, BookingId, Status.ToString(), ClientCharge, Currency, utcNow));

    public DamageFinding ToFinding() => new(Description, ClientCharge, Id);

    private static decimal Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
