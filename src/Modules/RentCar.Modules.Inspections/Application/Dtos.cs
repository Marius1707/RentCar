using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Inspections.Domain.Tree;

namespace RentCar.Modules.Inspections.Application;

// ---- Requests ----

/// <param name="BookingId">Required for Pickup / Return.</param>
/// <param name="VehicleId">Required for Maintenance (taken from the booking otherwise).</param>
public sealed record CreateInspectionRequest(InspectionKind Kind, Guid? BookingId, Guid? VehicleId, string? Reason = null);

public sealed record ReadingsRequest(int Mileage, int FuelLevelPercent, bool IsClean, string? Notes);

public sealed record ChecklistAnswer(string Code, ChecklistResult Result, string? Note);

public sealed record ChecklistRequest(IReadOnlyList<ChecklistAnswer> Items);

/// <param name="Photos">JPEG / PNG, base64 (data URLs accepted).</param>
public sealed record AddDamageRequest(VehicleZone Zone, VehicleComponent Component, DamageType Type, int Severity, string Description, IReadOnlyList<string>? Photos);

public sealed record PhotoRequest(string ImageBase64);

public sealed record ConfirmationOtpRequest(NotificationChannel Channel = NotificationChannel.Email);

public sealed record ConfirmWithOtpRequest(Guid ChallengeId, string Code);

public sealed record ConfirmHandwrittenRequest(string ImageBase64);

/// <param name="Amount">The repair cost; with a breakdown it is PartsCost + LaborCost.</param>
public sealed record EstimateRequest(decimal Amount, string? Note, decimal? PartsCost = null, decimal? LaborCost = null);

/// <param name="Amount">Defaults to the mechanic's estimate.</param>
public sealed record ApproveRequest(decimal? Amount);

public sealed record WaiveRequest(string Reason);

public sealed record DamageRateCardRequest(
    string Currency,
    IReadOnlyDictionary<DamageType, decimal> BaseCosts,
    IReadOnlyDictionary<VehicleComponent, decimal> ComponentFactors,
    IReadOnlyList<decimal> SeverityFactors);

// ---- Responses ----

public sealed record DamageDto(Guid Id, VehicleZone Zone, VehicleComponent Component, DamageType Type, int Severity, string Description, bool IsNew, int PhotoCount, DateTime RecordedAt, bool IsLate = false);

public sealed record InspectionDto(
    Guid Id,
    InspectionKind Kind,
    InspectionStatus Status,
    Guid PartnerId,
    Guid VehicleId,
    Guid? BookingId,
    Guid? CustomerId,
    Guid? InspectorId,
    int? Mileage,
    int? FuelLevelPercent,
    EnergySource EnergySource,
    bool? IsClean,
    string? Notes,
    IReadOnlyList<ChecklistItem> Checklist,
    IReadOnlyList<DamageDto> Damages,
    int DamageCount,
    int MaxSeverity,
    bool HasSevereDamage,
    Guid? PickupInspectionId,
    int? DrivenKm,
    int? MissingFuelPercent,
    DateTime StartedAt,
    DateTime? CompletedAt,
    string? ContentHash,
    ClientConfirmation? Confirmation,
    string? Reason = null);

public sealed record NewDamageDto(Guid DamageId, VehicleZone Zone, VehicleComponent Component, DamageType Type, int Severity, string Description,
    decimal SuggestedCost, Guid? DamageCaseId, DamageCaseStatus? CaseStatus);

public sealed record NewDamagesDto(Guid InspectionId, Guid? PickupInspectionId, IReadOnlyList<NewDamageDto> Damages, decimal SuggestedTotal, string Currency);

public sealed record TreeNodeDto(string Key, string Label, int DamageCount, int MaxSeverity, IReadOnlyList<TreeNodeDto> Children);

public sealed record DamageCaseDto(
    Guid Id,
    Guid PartnerId,
    Guid VehicleId,
    Guid? BookingId,
    Guid InspectionId,
    Guid DamageId,
    string Description,
    int Severity,
    DamageCaseStatus Status,
    decimal SuggestedCost,
    decimal? EstimatedCost,
    string? EstimateNote,
    decimal? ApprovedAmount,
    decimal ClientCharge,
    bool CoveredByInsurance,
    string Currency,
    string? WaiveReason,
    DateTime OpenedAt,
    DateTime? EstimatedAt,
    DateTime? ApprovedAt,
    DateTime? ClosedAt,
    bool IsLate = false,
    decimal? EstimatedPartsCost = null,
    decimal? EstimatedLaborCost = null);

/// <summary>An inspection the mechanic has to do on a day: a pickup or return of a booking, or a quality check of a work order.</summary>
public sealed record InspectionAgendaItemDto(
    InspectionKind Kind,
    DateTime ScheduledAt,
    bool IsOverdue,
    Guid PartnerId,
    Guid VehicleId,
    string RegistrationNumber,
    string Vehicle,
    Guid? BookingId,
    string? CustomerName,
    Guid? InspectionId,
    InspectionStatus? InspectionStatus,
    string? Reason);

public sealed record InspectionAgendaDto(DateOnly Date, IReadOnlyList<InspectionAgendaItemDto> Items);

public sealed record DamageRateCardDto(Guid PartnerId, bool IsDefault, string Currency, IReadOnlyDictionary<DamageType, decimal> BaseCosts,
    IReadOnlyDictionary<VehicleComponent, decimal> ComponentFactors, IReadOnlyList<decimal> SeverityFactors);

public sealed record InspectionPdf(string FileName, byte[] Content);

public sealed record InspectionPhoto(string ContentType, byte[] Content);

/// <summary>Who an inspection belongs to — what the multi-tenant proxy checks.</summary>
public sealed record InspectionOwner(Guid InspectionId, Guid PartnerId, Guid? CustomerId);

internal static class InspectionMappings
{
    public static InspectionDto ToDto(this Inspection i)
    {
        var tree = i.Tree();
        var ret = i as ReturnInspection;
        return new InspectionDto(
            i.Id, i.Kind, i.Status, i.PartnerId, i.VehicleId, i.BookingId, i.CustomerId, i.InspectorId, i.Mileage, i.FuelLevelPercent, i.EnergySource,
            i.IsClean, i.Notes, i.Checklist,
            i.Damages.OrderBy(d => d.RecordedAt).Select(d => new DamageDto(d.Id, d.Zone, d.Component, d.Type, d.Severity, d.Description, d.IsNew, d.Photos.Count, d.RecordedAt, d.IsLate)).ToList(),
            tree.DamageCount(), tree.MaxSeverity(), i.HasSevereDamage, ret?.PickupInspectionId, ret?.DrivenKm, ret?.MissingFuelPercent,
            i.StartedAt, i.CompletedAt, i.ContentHash, i.Confirmation, (i as MaintenanceInspection)?.Reason);
    }

    public static TreeNodeDto ToDto(this IInspectionNode node) =>
        new(node.Key, node.Label, node.DamageCount(), node.MaxSeverity(), node.Children.Select(c => c.ToDto()).ToList());

    public static DamageCaseDto ToDto(this DamageCase c) => new(
        c.Id, c.PartnerId, c.VehicleId, c.BookingId, c.InspectionId, c.DamageId, c.Description, c.Severity, c.Status, c.SuggestedCost, c.EstimatedCost,
        c.EstimateNote, c.ApprovedAmount, c.ClientCharge, c.CoveredByInsurance, c.Currency, c.WaiveReason, c.OpenedAt, c.EstimatedAt, c.ApprovedAt, c.ClosedAt, c.IsLate,
        c.EstimatedPartsCost, c.EstimatedLaborCost);

    public static DamageRateCardDto ToDto(this DamageRateCard r, bool isDefault) =>
        new(r.PartnerId, isDefault, r.Currency, r.BaseCosts, r.ComponentFactors, r.SeverityFactors);

    public static InspectionOwner Owner(this Inspection i) => new(i.Id, i.PartnerId, i.CustomerId);
}
