namespace RentCar.Modules.Reporting.Domain.ReadModel;

// Read model of the other modules' data. Keys are the owners' ids, so a repeated event updates the same row.

public static class VehicleStatusNames
{
    public const string Available = "Available";
    public const string InService = "InService";
    public const string Damaged = "Damaged";
    public const string Decommissioned = "Decommissioned";
}

/// <summary>A vehicle (Fleet): labels, class, location, current status, when it joined / left the fleet (occupancy denominator).</summary>
public sealed class VehicleFact
{
    private VehicleFact()
    {
        // EF Core
    }

    public Guid Id { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid LocationId { get; private set; }

    public VehicleClass Class { get; private set; }

    public string RegistrationNumber { get; private set; } = string.Empty;

    public string Make { get; private set; } = string.Empty;

    public string Model { get; private set; } = string.Empty;

    public string Status { get; private set; } = VehicleStatusNames.Available;

    public DateTime StatusChangedAt { get; private set; }

    public DateTime RegisteredAt { get; private set; }

    public DateTime? DecommissionedAt { get; private set; }

    public string Label => $"{RegistrationNumber} ({Make} {Model})".Trim();

    public static VehicleFact Create(Guid vehicleId, Guid partnerId, DateTime registeredAt) =>
        new() { Id = vehicleId, PartnerId = partnerId, RegisteredAt = registeredAt, StatusChangedAt = registeredAt };

    public bool ApplyDetails(VehicleDetailsChangedIntegrationEvent e)
    {
        var before = (LocationId, Class, RegistrationNumber, Make, Model, RegisteredAt);
        LocationId = e.LocationId;
        Class = e.Class;
        RegistrationNumber = e.RegistrationNumber;
        Make = e.Make;
        Model = e.Model;
        if (e.IsNew && e.OccurredOnUtc < RegisteredAt) RegisteredAt = e.OccurredOnUtc;
        return before != (LocationId, Class, RegistrationNumber, Make, Model, RegisteredAt);
    }

    public bool ApplyStatus(string status, DateTime occurredOnUtc)
    {
        if (occurredOnUtc < StatusChangedAt || (occurredOnUtc == StatusChangedAt && status == Status)) return false;

        Status = status;
        StatusChangedAt = occurredOnUtc;
        DecommissionedAt = status == VehicleStatusNames.Decommissioned ? occurredOnUtc : null;
        return true;
    }

    public static VehicleFact FromSnapshot(VehicleSnapshot s) => new()
    {
        Id = s.VehicleId,
        PartnerId = s.PartnerId,
        LocationId = s.LocationId,
        Class = s.Class,
        RegistrationNumber = s.RegistrationNumber,
        Make = s.Make,
        Model = s.Model,
        Status = s.Status,
        StatusChangedAt = s.RegisteredAt,
        RegisteredAt = s.RegisteredAt,
        DecommissionedAt = s.DecommissionedAt
    };
}

/// <summary>One status change of a vehicle (history: days in service). Unique on (vehicle, time, new status).</summary>
public sealed class VehicleStatusChange
{
    private VehicleStatusChange()
    {
        // EF Core
    }

    public Guid Id { get; private set; }

    public Guid VehicleId { get; private set; }

    public Guid PartnerId { get; private set; }

    public string FromStatus { get; private set; } = string.Empty;

    public string ToStatus { get; private set; } = string.Empty;

    public DateTime OccurredAt { get; private set; }

    public static VehicleStatusChange From(VehicleStatusChangedIntegrationEvent e) => new()
    {
        Id = Guid.CreateVersion7(),
        VehicleId = e.VehicleId,
        PartnerId = e.PartnerId,
        FromStatus = e.FromStatus,
        ToStatus = e.ToStatus,
        OccurredAt = e.OccurredOnUtc
    };
}

/// <summary>Money that moved (Payments): payment received, refund paid out, deposit part kept. Id = the owner's id.</summary>
public sealed class CashMovement
{
    private CashMovement()
    {
        // EF Core
    }

    public Guid Id { get; private set; }

    public string Kind { get; private set; } = CashMovementKinds.Payment;

    public Guid BookingId { get; private set; }

    public Guid PartnerId { get; private set; }

    /// <summary>Always positive; <see cref="SignedAmount"/> gives the direction.</summary>
    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = "MDL";

    public string? Method { get; private set; }

    public DateTime OccurredAt { get; private set; }

    public decimal SignedAmount => Kind == CashMovementKinds.Refund ? -Amount : Amount;

    public static CashMovement Create(Guid id, string kind, Guid bookingId, Guid partnerId, decimal amount, string currency, string? method, DateTime occurredAt) =>
        new() { Id = id, Kind = kind, BookingId = bookingId, PartnerId = partnerId, Amount = amount, Currency = currency, Method = method, OccurredAt = occurredAt };

    public static CashMovement FromSnapshot(CashMovementSnapshot s) => Create(s.Id, s.Kind, s.BookingId, s.PartnerId, s.Amount, s.Currency, s.Method, s.OccurredAt);
}

/// <summary>An issued invoice (Payments).</summary>
public sealed class InvoiceFact
{
    private InvoiceFact()
    {
        // EF Core
    }

    public Guid Id { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid? BookingId { get; private set; }

    public Guid? CustomerId { get; private set; }

    public string Number { get; private set; } = string.Empty;

    public string Type { get; private set; } = string.Empty;

    public decimal TotalGross { get; private set; }

    public string Currency { get; private set; } = "MDL";

    public DateTime IssuedAt { get; private set; }

    public static InvoiceFact Create(Guid id, Guid partnerId, Guid? bookingId, Guid? customerId, string number, string type, decimal totalGross, string currency, DateTime issuedAt) =>
        new() { Id = id, PartnerId = partnerId, BookingId = bookingId, CustomerId = customerId, Number = number, Type = type, TotalGross = totalGross, Currency = currency, IssuedAt = issuedAt };

    public static InvoiceFact FromSnapshot(InvoiceSnapshot s) => Create(s.InvoiceId, s.PartnerId, s.BookingId, s.CustomerId, s.Number, s.Type, s.TotalGross, s.Currency, s.IssuedAt);
}

public static class DamageStatusNames
{
    public const string Open = "Open";
    public const string Estimated = "Estimated";
    public const string Approved = "Approved";
    public const string Charged = "Charged";
    public const string Waived = "Waived";

    public static readonly IReadOnlySet<string> Undecided = new HashSet<string> { Open, Estimated };

    public static readonly IReadOnlySet<string> NotClosed = new HashSet<string> { Open, Estimated, Approved };
}

/// <summary>A damage case (Inspections): cost (estimate / approved amount) and what was recovered from the client.</summary>
public sealed class DamageFact
{
    private DamageFact()
    {
        // EF Core
    }

    public Guid Id { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid VehicleId { get; private set; }

    public Guid? BookingId { get; private set; }

    public Guid? CustomerId { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public int Severity { get; private set; }

    public bool IsLate { get; private set; }

    public string Status { get; private set; } = DamageStatusNames.Open;

    public decimal SuggestedCost { get; private set; }

    public decimal? EstimatedCost { get; private set; }

    public decimal? ApprovedAmount { get; private set; }

    /// <summary>What the client pays (0 with full insurance or when waived).</summary>
    public decimal ClientCharge { get; private set; }

    public string Currency { get; private set; } = "MDL";

    public DateTime OpenedAt { get; private set; }

    public DateTime? ApprovedAt { get; private set; }

    public DateTime? ClosedAt { get; private set; }

    /// <summary>Cost of the damage: the approved amount, else the mechanic's estimate, else the suggested cost.</summary>
    public decimal Cost => ApprovedAmount ?? EstimatedCost ?? SuggestedCost;

    /// <summary>Recovered from the client: charged at the return, or invoiced separately for a late damage.</summary>
    public decimal Recovered => Status == DamageStatusNames.Charged ? ClientCharge : 0m;

    public static DamageFact Open(DamageCaseOpenedIntegrationEvent e) => new()
    {
        Id = e.DamageCaseId,
        PartnerId = e.PartnerId,
        VehicleId = e.VehicleId,
        BookingId = e.BookingId,
        CustomerId = e.CustomerId,
        Description = e.Description,
        Severity = e.Severity,
        IsLate = e.IsLate,
        SuggestedCost = e.SuggestedCost,
        Currency = e.Currency,
        OpenedAt = e.OccurredOnUtc
    };

    public bool ApplyEstimated(DamageCaseEstimatedIntegrationEvent e)
    {
        var changed = EstimatedCost != e.EstimatedCost || Status == DamageStatusNames.Open;
        EstimatedCost = e.EstimatedCost;
        if (Status == DamageStatusNames.Open) Status = DamageStatusNames.Estimated;
        return changed;
    }

    public bool ApplyApproved(DamageCaseApprovedIntegrationEvent e)
    {
        var changed = ApprovedAmount != e.ApprovedAmount || ApprovedAt != e.OccurredOnUtc;
        ApprovedAmount = e.ApprovedAmount;
        ApprovedAt = e.OccurredOnUtc;
        if (DamageStatusNames.Undecided.Contains(Status)) Status = DamageStatusNames.Approved;
        return changed;
    }

    public bool ApplyClosed(DamageCaseClosedIntegrationEvent e)
    {
        var changed = Status != e.Status || ClientCharge != e.ClientCharge || ClosedAt != e.OccurredOnUtc;
        Status = e.Status;
        ClientCharge = e.ClientCharge;
        ClosedAt = e.OccurredOnUtc;
        return changed;
    }

    /// <summary>The customer is not in older events: taken from the booking when known.</summary>
    public void AttachCustomer(Guid customerId) => CustomerId ??= customerId;

    public static DamageFact FromSnapshot(DamageCaseSnapshot s) => new()
    {
        Id = s.DamageCaseId,
        PartnerId = s.PartnerId,
        VehicleId = s.VehicleId,
        BookingId = s.BookingId,
        CustomerId = s.CustomerId,
        Description = s.Description,
        Severity = s.Severity,
        IsLate = s.IsLate,
        Status = s.Status,
        SuggestedCost = s.SuggestedCost,
        EstimatedCost = s.EstimatedCost,
        ApprovedAmount = s.ApprovedAmount,
        ClientCharge = s.ClientCharge,
        Currency = s.Currency,
        OpenedAt = s.OpenedAt,
        ApprovedAt = s.ApprovedAt,
        ClosedAt = s.ClosedAt
    };
}

/// <summary>A closed work order (Maintenance): its total cost.</summary>
public sealed class WorkOrderFact
{
    private WorkOrderFact()
    {
        // EF Core
    }

    public Guid Id { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid VehicleId { get; private set; }

    public string Number { get; private set; } = string.Empty;

    public string Kind { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public decimal TotalCost { get; private set; }

    public string Currency { get; private set; } = "MDL";

    public DateTime ClosedAt { get; private set; }

    public static WorkOrderFact Create(Guid id, Guid partnerId, Guid vehicleId, string number, string kind, string title, decimal totalCost, string currency, DateTime closedAt) =>
        new() { Id = id, PartnerId = partnerId, VehicleId = vehicleId, Number = number, Kind = kind, Title = title, TotalCost = totalCost, Currency = currency, ClosedAt = closedAt };

    public static WorkOrderFact FromSnapshot(WorkOrderSnapshot s) => Create(s.WorkOrderId, s.PartnerId, s.VehicleId, s.Number, s.Kind, s.Title, s.TotalCost, s.Currency, s.ClosedAt);
}

/// <summary>The latest document of a type of a vehicle (Fleet): RCA, CASCO, ITP, VIGNETTE. Key: (vehicle, type).</summary>
public sealed class DocumentFact
{
    private DocumentFact()
    {
        // EF Core
    }

    public Guid VehicleId { get; private set; }

    public string Type { get; private set; } = string.Empty;

    public Guid PartnerId { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public DateOnly ExpiresOn { get; private set; }

    public static DocumentFact Create(Guid vehicleId, Guid partnerId, string type, DateOnly validFrom, DateOnly expiresOn) =>
        new() { VehicleId = vehicleId, PartnerId = partnerId, Type = type, ValidFrom = validFrom, ExpiresOn = expiresOn };

    /// <summary>Keeps the document that expires last (an older one delivered late does not replace a renewal).</summary>
    public bool Apply(DateOnly validFrom, DateOnly expiresOn)
    {
        if (expiresOn <= ExpiresOn) return false;
        (ValidFrom, ExpiresOn) = (validFrom, expiresOn);
        return true;
    }
}

/// <summary>A scheduled report already sent (one row per period and scope).</summary>
public sealed class ScheduledReportRun
{
    private ScheduledReportRun()
    {
        // EF Core
    }

    public Guid Id { get; private set; }

    /// <summary>E.g. "weekly:2026-11-23".</summary>
    public string Key { get; private set; } = string.Empty;

    public DateTime RanAt { get; private set; }

    public int Recipients { get; private set; }

    public static ScheduledReportRun Create(string key, DateTime ranAt, int recipients) =>
        new() { Id = Guid.CreateVersion7(), Key = key, RanAt = ranAt, Recipients = recipients };
}
