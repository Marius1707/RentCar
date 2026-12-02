namespace RentCar.Modules.Inspections.Domain.Creation;

/// <summary>What an inspection is created for (gathered from Booking and Fleet).</summary>
/// <param name="BookedExtras">Extras of the booking whose presence is checked (child seat, GPS …).</param>
/// <param name="Pickup">For a return inspection: the completed pickup inspection to compare with.</param>
public sealed record InspectionRequest(
    Guid PartnerId,
    Guid VehicleId,
    FuelType FuelType,
    Guid? BookingId,
    Guid? CustomerId,
    Guid? InspectorId,
    IReadOnlyList<ExtraType> BookedExtras,
    PickupReference? Pickup = null,
    string? Reason = null)
{
    public EnergySource EnergySource => FuelType == FuelType.Electric ? EnergySource.Battery : EnergySource.Fuel;
}

/// <summary>
/// FACTORY METHOD (spec §12, #1). <see cref="CreateInspection"/> is the factory method: each subclass decides which
/// inspection it produces and with which checklist. Callers pick a creator by <see cref="Kind"/> and never construct
/// an inspection themselves.
/// </summary>
public abstract class InspectionCreator
{
    public abstract InspectionKind Kind { get; }

    /// <summary>The factory method.</summary>
    public abstract Inspection CreateInspection(InspectionRequest request, DateTime utcNow);

    /// <summary>Mandatory equipment of a car in Moldova, plus the extras of the booking.</summary>
    protected static IEnumerable<ChecklistItem> Equipment(InspectionRequest request)
    {
        yield return Item("EQ_SPARE_WHEEL", ChecklistCategory.Equipment, "Roată de rezervă sau kit de reparație");
        yield return Item("EQ_JACK", ChecklistCategory.Equipment, "Cric și cheie de roți");
        yield return Item("EQ_TRIANGLE", ChecklistCategory.Equipment, "Triunghi reflectorizant");
        yield return Item("EQ_FIRST_AID", ChecklistCategory.Equipment, "Trusă medicală (în termen)");
        yield return Item("EQ_EXTINGUISHER", ChecklistCategory.Equipment, "Stingător (în termen)");
        yield return Item("EQ_VEST", ChecklistCategory.Equipment, "Vestă reflectorizantă");
        yield return Item("EQ_KEYS", ChecklistCategory.Equipment, "Chei / card de pornire");

        foreach (var extra in request.BookedExtras.Distinct().Where(e => e is not (ExtraType.FullInsurance or ExtraType.UnlimitedKm
                     or ExtraType.AdditionalDriver or ExtraType.OneWayDropOff or ExtraType.AddressDelivery or ExtraType.CrossBorderPermit or ExtraType.YoungDriverFee)))
        {
            yield return Item($"EXTRA_{extra.ToString().ToUpperInvariant()}", ChecklistCategory.Equipment, $"Extra rezervat: {extra}");
        }
    }

    protected static ChecklistItem Item(string code, ChecklistCategory category, string label) => new(code, category, label);
}

/// <summary>Handover: equipment, documents in the car, initial condition.</summary>
public sealed class PickupInspectionCreator : InspectionCreator
{
    public override InspectionKind Kind => InspectionKind.Pickup;

    public override Inspection CreateInspection(InspectionRequest request, DateTime utcNow) =>
        new PickupInspection(
            request.PartnerId, request.VehicleId, Required(request.BookingId), Required(request.CustomerId), request.InspectorId, request.EnergySource,
            Checklist(request), utcNow);

    private static IEnumerable<ChecklistItem> Checklist(InspectionRequest request) =>
    [
        .. Equipment(request),
        Item("DOC_REGISTRATION", ChecklistCategory.Documents, "Certificat de înmatriculare în mașină"),
        Item("DOC_RCA", ChecklistCategory.Documents, "Poliță RCA în mașină"),
        Item("DOC_ITP", ChecklistCategory.Documents, "Certificat ITP în mașină"),
        Item("DOC_CONTRACT", ChecklistCategory.Documents, "Copia contractului de închiriere"),
        Item("COND_EXTERIOR_CLEAN", ChecklistCategory.Condition, "Exterior curat"),
        Item("COND_INTERIOR_CLEAN", ChecklistCategory.Condition, "Interior curat"),
        Item("COND_TYRES", ChecklistCategory.Condition, "Anvelope în stare bună, presiune corectă"),
        Item("COND_LIGHTS", ChecklistCategory.Condition, "Lumini și semnalizări funcționale"),
        Item("COND_DASHBOARD", ChecklistCategory.Condition, "Fără martori de avarie pe bord"),
        Item("COND_ODOMETER_PHOTO", ChecklistCategory.Condition,
            request.EnergySource == EnergySource.Battery ? "Fotografie kilometraj și nivel baterie" : "Fotografie kilometraj și nivel combustibil")
    ];

    private static Guid Required(Guid? id) => id ?? throw new ArgumentException("A pickup inspection belongs to a booking and its client.");
}

/// <summary>Return: equipment and documents back, plus missing fuel, driven km, cleanliness and the comparison with the pickup.</summary>
public sealed class ReturnInspectionCreator : InspectionCreator
{
    public override InspectionKind Kind => InspectionKind.Return;

    public override Inspection CreateInspection(InspectionRequest request, DateTime utcNow) =>
        new ReturnInspection(
            request.PartnerId, request.VehicleId, Required(request.BookingId), Required(request.CustomerId), request.InspectorId, request.EnergySource,
            request.Pickup, Checklist(request), utcNow);

    private static IEnumerable<ChecklistItem> Checklist(InspectionRequest request) =>
    [
        .. Equipment(request),
        Item("DOC_RETURNED", ChecklistCategory.Documents, "Certificat de înmatriculare, RCA și ITP returnate în mașină"),
        Item(ChecklistCodes.FuelLevel, ChecklistCategory.Return,
            request.EnergySource == EnergySource.Battery ? "Nivel baterie față de predare" : "Nivel combustibil față de predare (combustibil lipsă)"),
        Item(ChecklistCodes.Mileage, ChecklistCategory.Return, "Kilometri parcurși față de predare (km depășiți)"),
        Item(ChecklistCodes.Cleanliness, ChecklistCategory.Return, "Curățenie interior și exterior"),
        Item(ChecklistCodes.NoNewDamage, ChecklistCategory.Return, "Comparare cu predarea: fără daune noi"),
        Item("RET_PERSONAL_ITEMS", ChecklistCategory.Return, "Fără obiecte personale uitate"),
        Item("RET_DASHBOARD", ChecklistCategory.Return, "Fără martori de avarie noi pe bord")
    ];

    private static Guid Required(Guid? id) => id ?? throw new ArgumentException("A return inspection belongs to a booking and its client.");
}

/// <summary>Technical check of a vehicle in the workshop — the creator the Maintenance module will use.</summary>
public sealed class MaintenanceInspectionCreator : InspectionCreator
{
    public override InspectionKind Kind => InspectionKind.Maintenance;

    public override Inspection CreateInspection(InspectionRequest request, DateTime utcNow) =>
        new MaintenanceInspection(request.PartnerId, request.VehicleId, request.InspectorId, request.EnergySource, request.Reason, Checklist(request), utcNow);

    private static IEnumerable<ChecklistItem> Checklist(InspectionRequest request) =>
    [
        Item("TECH_TYRE_TREAD", ChecklistCategory.Technical, "Profil anvelope ≥ 1,6 mm (vară) / 4 mm (iarnă)"),
        Item("TECH_BRAKES", ChecklistCategory.Technical, "Plăcuțe și discuri de frână"),
        Item("TECH_FLUIDS", ChecklistCategory.Technical, request.EnergySource == EnergySource.Battery ? "Lichid de răcire și de frână" : "Ulei, lichid de răcire, lichid de frână"),
        Item("TECH_BATTERY", ChecklistCategory.Technical, request.EnergySource == EnergySource.Battery ? "Starea bateriei de tracțiune (SoH)" : "Baterie 12 V"),
        Item("TECH_LIGHTS", ChecklistCategory.Technical, "Lumini și semnalizări"),
        Item("TECH_WIPERS", ChecklistCategory.Technical, "Ștergătoare și lichid de parbriz"),
        Item("TECH_SUSPENSION", ChecklistCategory.Technical, "Suspensie și direcție"),
        Item("DOC_VALIDITY", ChecklistCategory.Documents, "RCA și ITP în termen")
    ];
}

/// <summary>Picks the creator of a kind (all creators come from DI).</summary>
public sealed class InspectionCreatorProvider(IEnumerable<InspectionCreator> creators)
{
    private readonly IReadOnlyDictionary<InspectionKind, InspectionCreator> _byKind = creators.ToDictionary(c => c.Kind);

    public InspectionCreator For(InspectionKind kind) =>
        _byKind.TryGetValue(kind, out var creator) ? creator : throw new InvalidOperationException($"No inspection creator registered for {kind}.");
}
