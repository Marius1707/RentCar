using RentCar.Modules.Inspections.Domain.Tree;
using RentCar.Shared.Domain;
using RentCar.Shared.Hashing;
using RentCar.Shared.Results;

namespace RentCar.Modules.Inspections.Domain;

/// <summary>One line of the checklist (immutable; answering replaces it).</summary>
public sealed record ChecklistItem(string Code, ChecklistCategory Category, string Label, ChecklistResult Result = ChecklistResult.NotChecked, string? Note = null);

/// <summary>The client's confirmation of the report, recorded through the Contracts signing mechanism.</summary>
public sealed record ClientConfirmation(
    Guid SignatureId,
    DocumentSignatureMethod Method,
    string SignerName,
    DateTime SignedAt,
    string ContentHash,
    string? IpAddress,
    string? ImageKey);

/// <summary>The pickup a return inspection is compared with (the pickup inspection, or only the booking's pickup readings).</summary>
public sealed record PickupReference(Guid? InspectionId, int Mileage, int FuelLevelPercent);

/// <summary>
/// An inspection (spec §7) — the PRODUCT of the Factory Method: <see cref="PickupInspection"/>,
/// <see cref="ReturnInspection"/> or <see cref="MaintenanceInspection"/>, each made by its
/// <see cref="Creation.InspectionCreator"/> with its own checklist. Draft → Completed → ConfirmedByClient.
/// </summary>
public abstract class Inspection : AggregateRoot
{
    private readonly List<Damage> _damages = [];

    protected Inspection()
    {
        // EF Core
    }

    protected Inspection(InspectionKind kind, Guid partnerId, Guid vehicleId, Guid? bookingId, Guid? customerId, Guid? inspectorId,
        EnergySource energySource, IEnumerable<ChecklistItem> checklist, DateTime utcNow)
    {
        Kind = kind;
        PartnerId = partnerId;
        VehicleId = vehicleId;
        BookingId = bookingId;
        CustomerId = customerId;
        InspectorId = inspectorId;
        EnergySource = energySource;
        Checklist = checklist.ToList();
        StartedAt = utcNow;
        Status = InspectionStatus.Draft;
    }

    public InspectionKind Kind { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid VehicleId { get; private set; }

    public Guid? BookingId { get; private set; }

    public Guid? CustomerId { get; private set; }

    /// <summary>Operator or mechanic who started it.</summary>
    public Guid? InspectorId { get; private set; }

    public Guid? CompletedBy { get; private set; }

    public InspectionStatus Status { get; private set; }

    public int? Mileage { get; private set; }

    /// <summary>Fuel or battery level, see <see cref="EnergySource"/>.</summary>
    public int? FuelLevelPercent { get; private set; }

    public EnergySource EnergySource { get; private set; }

    public bool? IsClean { get; private set; }

    public string? Notes { get; private set; }

    public IReadOnlyList<ChecklistItem> Checklist { get; private set; } = [];

    public IReadOnlyList<Damage> Damages => _damages;

    public DateTime StartedAt { get; private set; }

    public DateTime? CompletedAt { get; private set; }

    /// <summary>A new damage at least as severe as the company threshold (vehicle → Damaged).</summary>
    public bool HasSevereDamage { get; private set; }

    /// <summary>SHA-256 of the completed report — what the client confirms.</summary>
    public string? ContentHash { get; private set; }

    public ClientConfirmation? Confirmation { get; private set; }

    public IEnumerable<Damage> NewDamages => _damages.Where(d => d.IsNew);

    /// <summary>COMPOSITE view: vehicle → zones → components → damages.</summary>
    public VehicleNode Tree() => InspectionTreeBuilder.Build(this);

    // ---- Draft ----

    public Result RecordReadings(int mileage, int fuelLevelPercent, bool isClean, string? notes)
    {
        if (Status != InspectionStatus.Draft) return InspectionErrors.NotEditable(Status);
        if (mileage < 0) return InspectionErrors.InvalidReading("The mileage cannot be negative.");
        if (fuelLevelPercent is < 0 or > 100) return InspectionErrors.InvalidReading("The fuel / battery level goes from 0 to 100%.");

        var allowed = CheckMileage(mileage);
        if (allowed.IsFailure) return allowed;

        Mileage = mileage;
        FuelLevelPercent = fuelLevelPercent;
        IsClean = isClean;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        return Result.Success();
    }

    public Result AnswerChecklist(string code, ChecklistResult result, string? note)
    {
        if (Status != InspectionStatus.Draft) return InspectionErrors.NotEditable(Status);

        var index = Checklist.ToList().FindIndex(i => i.Code == code);
        if (index < 0) return InspectionErrors.UnknownChecklistItem(code);

        var items = Checklist.ToList();
        items[index] = items[index] with { Result = result, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim() };
        Checklist = items;
        return Result.Success();
    }

    public Result<Damage> AddDamage(VehicleZone zone, VehicleComponent component, DamageType type, int severity, string description, IEnumerable<string> photoKeys, DateTime utcNow)
    {
        if (Status != InspectionStatus.Draft) return InspectionErrors.NotEditable(Status);
        if (!VehicleLayout.Contains(zone, component)) return InspectionErrors.ComponentNotInZone(zone, component);
        if (severity is < 1 or > 5) return InspectionErrors.InvalidSeverity;

        var damage = new Damage(Id, zone, component, type, severity, description.Trim(), photoKeys, utcNow);
        _damages.Add(damage);
        return damage;
    }

    public Result RemoveDamage(Guid damageId)
    {
        if (Status != InspectionStatus.Draft) return InspectionErrors.NotEditable(Status);
        var damage = FindDamage(damageId);
        if (damage is null) return InspectionErrors.DamageNotFound(damageId);

        _damages.Remove(damage);
        return Result.Success();
    }

    public Result AddDamagePhoto(Guid damageId, string photoKey, int maxPhotos)
    {
        if (Status != InspectionStatus.Draft) return InspectionErrors.NotEditable(Status);
        var damage = FindDamage(damageId);
        if (damage is null) return InspectionErrors.DamageNotFound(damageId);
        return damage.AddPhoto(photoKey, maxPhotos);
    }

    public Damage? FindDamage(Guid damageId) => _damages.FirstOrDefault(d => d.Id == damageId);

    /// <summary>
    /// A damage found on a returned car after the inspection was completed (e.g. during cleaning). It is new by
    /// definition and marked as reported late; the confirmed report (and its hash) stays as the client confirmed it.
    /// </summary>
    public Result<Damage> AddLateDamage(VehicleZone zone, VehicleComponent component, DamageType type, int severity, string description, IEnumerable<string> photoKeys, DateTime utcNow)
    {
        if (Kind != InspectionKind.Return) return InspectionErrors.LateDamageOnlyOnReturn;
        if (Status == InspectionStatus.Draft) return InspectionErrors.NotCompleted;
        if (!VehicleLayout.Contains(zone, component)) return InspectionErrors.ComponentNotInZone(zone, component);
        if (severity is < 1 or > 5) return InspectionErrors.InvalidSeverity;

        var damage = new Damage(Id, zone, component, type, severity, description.Trim(), photoKeys, utcNow);
        damage.MarkNew(true);
        damage.MarkLate();
        _damages.Add(damage);
        return damage;
    }

    // ---- Completion ----

    /// <summary>
    /// Freezes the report: readings are required; <paramref name="newDamageIds"/> (found by comparing with the pickup)
    /// are marked new; the content hash is computed and the event for Fleet is raised (outbox).
    /// </summary>
    public Result Complete(IReadOnlySet<Guid> newDamageIds, int severeSeverity, Guid? completedBy, DateTime utcNow)
    {
        if (Status != InspectionStatus.Draft) return InspectionErrors.NotEditable(Status);
        if (Mileage is null || FuelLevelPercent is null || IsClean is null) return InspectionErrors.ReadingsMissing;

        foreach (var damage in _damages)
        {
            damage.MarkNew(newDamageIds.Contains(damage.Id));
        }

        HasSevereDamage = _damages.Any(d => d.IsNew && d.Severity >= severeSeverity);
        Checklist = AutoChecklist(Checklist).ToList();
        CompletedBy = completedBy;
        CompletedAt = utcNow;
        Status = InspectionStatus.Completed;
        ContentHash = ComputeContentHash();

        Raise(new VehicleInspectedIntegrationEvent(
            Id, Kind, VehicleId, BookingId, Mileage.Value, FuelLevelPercent.Value, _damages.Count(d => d.IsNew), HasSevereDamage, utcNow));
        return Result.Success();
    }

    public Result ConfirmByClient(ClientConfirmation confirmation)
    {
        if (CustomerId is null) return InspectionErrors.NoClient;
        if (Status == InspectionStatus.ConfirmedByClient) return InspectionErrors.AlreadyConfirmed;
        if (Status != InspectionStatus.Completed) return InspectionErrors.NotCompleted;
        if (confirmation.ContentHash != ContentHash) return InspectionErrors.ContentChanged;

        Confirmation = confirmation;
        Status = InspectionStatus.ConfirmedByClient;
        return Result.Success();
    }

    public string ComputeContentHash() => CanonicalJson.Hash(new
    {
        Document = "InspectionReport",
        Id,
        Kind,
        PartnerId,
        VehicleId,
        BookingId,
        Mileage,
        FuelLevelPercent,
        EnergySource,
        IsClean,
        Notes,
        Checklist,
        Damages = _damages.Where(d => !d.IsLate).OrderBy(d => d.RecordedAt).ThenBy(d => d.Id).Select(d => new
        {
            d.Id, d.Zone, d.Component, d.Type, d.Severity, d.Description, d.IsNew, Photos = d.Photos.Count
        }),
        CompletedAt
    });

    public InspectionReport ToReport(IReadOnlyList<DamageFinding> charges) =>
        new(Id, new VehicleCondition(Mileage ?? 0, FuelLevelPercent ?? 0, IsClean ?? true, Notes), charges, HasSevereDamage, CompletedAt);

    /// <summary>Kind-specific check of the mileage (a return cannot be below the pickup).</summary>
    protected virtual Result CheckMileage(int mileage) => Result.Success();

    /// <summary>Checklist lines answered from the readings when the inspection is completed.</summary>
    protected virtual IEnumerable<ChecklistItem> AutoChecklist(IReadOnlyList<ChecklistItem> items) => items;
}

/// <summary>At handover: equipment, documents in the car, initial condition. Every damage found is pre-existing.</summary>
public sealed class PickupInspection : Inspection
{
    private PickupInspection()
    {
        // EF Core
    }

    internal PickupInspection(Guid partnerId, Guid vehicleId, Guid bookingId, Guid customerId, Guid? inspectorId, EnergySource energySource,
        IEnumerable<ChecklistItem> checklist, DateTime utcNow)
        : base(InspectionKind.Pickup, partnerId, vehicleId, bookingId, customerId, inspectorId, energySource, checklist, utcNow)
    {
    }
}

/// <summary>At return: as at pickup, plus missing fuel, driven km, cleanliness and the comparison with the pickup.</summary>
public sealed class ReturnInspection : Inspection
{
    private ReturnInspection()
    {
        // EF Core
    }

    internal ReturnInspection(Guid partnerId, Guid vehicleId, Guid bookingId, Guid customerId, Guid? inspectorId, EnergySource energySource,
        PickupReference? pickup, IEnumerable<ChecklistItem> checklist, DateTime utcNow)
        : base(InspectionKind.Return, partnerId, vehicleId, bookingId, customerId, inspectorId, energySource, checklist, utcNow)
    {
        PickupInspectionId = pickup?.InspectionId;
        PickupMileage = pickup?.Mileage;
        PickupFuelLevelPercent = pickup?.FuelLevelPercent;
    }

    public Guid? PickupInspectionId { get; private set; }

    public int? PickupMileage { get; private set; }

    public int? PickupFuelLevelPercent { get; private set; }

    public int? DrivenKm => Mileage is { } now && PickupMileage is { } start ? now - start : null;

    public int MissingFuelPercent => FuelLevelPercent is { } now && PickupFuelLevelPercent is { } start ? Math.Max(0, start - now) : 0;

    protected override Result CheckMileage(int mileage) =>
        PickupMileage is { } start && mileage < start ? InspectionErrors.MileageBelowPickup(start) : Result.Success();

    protected override IEnumerable<ChecklistItem> AutoChecklist(IReadOnlyList<ChecklistItem> items)
    {
        var newDamages = NewDamages.Count();
        foreach (var item in items)
        {
            yield return item.Code switch
            {
                ChecklistCodes.FuelLevel => item with
                {
                    Result = MissingFuelPercent > 0 ? ChecklistResult.NotOk : ChecklistResult.Ok,
                    Note = MissingFuelPercent > 0 ? $"Lipsesc {MissingFuelPercent}% față de predare" : item.Note
                },
                ChecklistCodes.Mileage => item with
                {
                    Result = item.Result == ChecklistResult.NotChecked ? ChecklistResult.Ok : item.Result,
                    Note = DrivenKm is { } km ? $"Parcurși {km} km (depășirea se taxează la închidere)" : item.Note
                },
                ChecklistCodes.Cleanliness when item.Result == ChecklistResult.NotChecked => item with
                {
                    Result = IsClean == true ? ChecklistResult.Ok : ChecklistResult.NotOk
                },
                ChecklistCodes.NoNewDamage => item with
                {
                    Result = newDamages == 0 ? ChecklistResult.Ok : ChecklistResult.NotOk,
                    Note = newDamages == 0 ? "Nicio daună nouă față de predare" : $"{newDamages} daune noi față de predare"
                },
                _ => item
            };
        }
    }
}

/// <summary>Technical inspection of a vehicle out of any booking (used by the Maintenance module).</summary>
public sealed class MaintenanceInspection : Inspection
{
    private MaintenanceInspection()
    {
        // EF Core
    }

    internal MaintenanceInspection(Guid partnerId, Guid vehicleId, Guid? inspectorId, EnergySource energySource, string? reason,
        IEnumerable<ChecklistItem> checklist, DateTime utcNow)
        : base(InspectionKind.Maintenance, partnerId, vehicleId, null, null, inspectorId, energySource, checklist, utcNow)
    {
        Reason = reason;
    }

    /// <summary>Why it was done (scheduled service, work order …).</summary>
    public string? Reason { get; private set; }
}

/// <summary>A damage on a component of a zone, with photos; new (since the pickup) or pre-existing.</summary>
public sealed class Damage : BaseEntity
{
    private List<string> _photos = [];

    private Damage()
    {
        // EF Core
    }

    internal Damage(Guid inspectionId, VehicleZone zone, VehicleComponent component, DamageType type, int severity, string description,
        IEnumerable<string> photoKeys, DateTime utcNow)
    {
        InspectionId = inspectionId;
        Zone = zone;
        Component = component;
        Type = type;
        Severity = severity;
        Description = description;
        _photos = photoKeys.ToList();
        RecordedAt = utcNow;
    }

    public Guid InspectionId { get; private set; }

    public VehicleZone Zone { get; private set; }

    public VehicleComponent Component { get; private set; }

    public DamageType Type { get; private set; }

    /// <summary>1 (cosmetic) … 5 (vehicle unusable).</summary>
    public int Severity { get; private set; }

    public string Description { get; private set; } = null!;

    /// <summary>File storage keys of the photos.</summary>
    public IReadOnlyList<string> Photos => _photos;

    /// <summary>Found at return and not there at pickup.</summary>
    public bool IsNew { get; private set; }

    public DateTime RecordedAt { get; private set; }

    /// <summary>Reported after the inspection was completed (and usually after the booking was closed).</summary>
    public bool IsLate { get; private set; }

    internal void MarkLate() => IsLate = true;

    internal Result AddPhoto(string key, int maxPhotos)
    {
        if (_photos.Count >= maxPhotos) return InspectionErrors.TooManyPhotos(maxPhotos);
        _photos = [.. _photos, key];
        return Result.Success();
    }

    internal void MarkNew(bool isNew) => IsNew = isNew;
}

/// <summary>Codes of the checklist items that are evaluated automatically.</summary>
public static class ChecklistCodes
{
    public const string FuelLevel = "RET_FUEL";
    public const string Mileage = "RET_KM";
    public const string Cleanliness = "RET_CLEAN";
    public const string NoNewDamage = "RET_NO_NEW_DAMAGE";
}
