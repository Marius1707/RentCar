namespace RentCar.Modules.Inspections.Domain.Tree;

/// <summary>
/// VISITOR (spec §12, reserve pattern): operations over the Composite tree without changing the node classes.
/// The tree calls back the method of the node's concrete type (double dispatch); traversal is depth-first,
/// a group before its children.
/// </summary>
public interface IInspectionVisitor
{
    void VisitVehicle(VehicleNode vehicle);

    void VisitZone(ZoneNode zone);

    void VisitComponent(ComponentNode component);

    void VisitDamage(DamageNode damage);
}

/// <summary>Base with no-op visits, so a visitor overrides only what it needs.</summary>
public abstract class InspectionVisitor : IInspectionVisitor
{
    public virtual void VisitVehicle(VehicleNode vehicle)
    {
    }

    public virtual void VisitZone(ZoneNode zone)
    {
    }

    public virtual void VisitComponent(ComponentNode component)
    {
    }

    public virtual void VisitDamage(DamageNode damage)
    {
    }
}

public sealed record DamageCostLine(Guid DamageId, VehicleZone Zone, VehicleComponent Component, DamageType Type, int Severity, string Description, decimal Cost);

/// <summary>Estimated repair cost of each damage: base cost of the type × component factor × severity factor (the company's rate card).</summary>
public sealed class DamageCostEstimationVisitor(DamageRateCard rates, Func<DamageNode, bool>? include = null) : InspectionVisitor
{
    private readonly List<DamageCostLine> _lines = [];

    public IReadOnlyList<DamageCostLine> Lines => _lines;

    public decimal Total => _lines.Sum(l => l.Cost);

    public string Currency => rates.Currency;

    public override void VisitDamage(DamageNode damage)
    {
        if (include is not null && !include(damage)) return;

        _lines.Add(new DamageCostLine(damage.DamageId, damage.Zone, damage.Component, damage.Type, damage.Severity, damage.Description,
            rates.Estimate(damage.Type, damage.Component, damage.Severity)));
    }
}

/// <summary>Compares a return inspection with the pickup one: the damages of the visited tree the pickup did not have.</summary>
public sealed class NewDamageDetectionVisitor : InspectionVisitor
{
    private readonly ILookup<(VehicleZone, VehicleComponent), DamageNode> _atPickup;
    private readonly List<DamageNode> _newDamages = [];

    /// <param name="pickup">Tree of the pickup inspection; null when there was none (then every damage is new).</param>
    public NewDamageDetectionVisitor(IInspectionNode? pickup)
    {
        var collector = new DamageCollector();
        pickup?.Accept(collector);
        _atPickup = collector.Damages.ToLookup(d => (d.Zone, d.Component));
    }

    public IReadOnlyList<DamageNode> NewDamages => _newDamages;

    public IReadOnlySet<Guid> NewDamageIds => _newDamages.Select(d => d.DamageId).ToHashSet();

    public override void VisitDamage(DamageNode damage)
    {
        if (!DamageMatching.IsCoveredBy(damage, _atPickup[(damage.Zone, damage.Component)]))
        {
            _newDamages.Add(damage);
        }
    }

    private sealed class DamageCollector : InspectionVisitor
    {
        public List<DamageNode> Damages { get; } = [];

        public override void VisitDamage(DamageNode damage) => Damages.Add(damage);
    }
}

public sealed record ReportDamageLine(Guid DamageId, DamageType Type, int Severity, string Description, bool IsNew, int PhotoCount);

public sealed record ReportComponentSection(VehicleComponent Component, IReadOnlyList<ReportDamageLine> Damages);

public sealed record ReportZoneSection(VehicleZone Zone, int DamageCount, int MaxSeverity, IReadOnlyList<ReportComponentSection> Components);

/// <summary>Data of the PDF report: every zone with its count, only the damaged components, and the totals.</summary>
public sealed record InspectionReportModel(
    Guid InspectionId,
    InspectionKind Kind,
    IReadOnlyList<ReportZoneSection> Zones,
    int TotalDamages,
    int NewDamages,
    int MaxSeverity);

/// <summary>Collects the data of the inspection report from the tree (the PDF renderer only formats it).</summary>
public sealed class InspectionReportVisitor : InspectionVisitor
{
    private readonly List<(ZoneNode Node, List<ReportComponentSection> Components)> _zones = [];
    private List<ReportDamageLine>? _currentDamages;
    private Guid _inspectionId;
    private InspectionKind _kind;

    public override void VisitVehicle(VehicleNode vehicle)
    {
        _inspectionId = vehicle.InspectionId;
        _kind = vehicle.Kind;
    }

    public override void VisitZone(ZoneNode zone) => _zones.Add((zone, []));

    public override void VisitComponent(ComponentNode component)
    {
        _currentDamages = null;
        if (component.DamageCount() == 0) return;

        _currentDamages = [];
        _zones[^1].Components.Add(new ReportComponentSection(component.Component, _currentDamages));
    }

    public override void VisitDamage(DamageNode damage) =>
        _currentDamages?.Add(new ReportDamageLine(damage.DamageId, damage.Type, damage.Severity, damage.Description, damage.IsNew, damage.PhotoCount));

    public InspectionReportModel Result()
    {
        var zones = _zones.Select(z => new ReportZoneSection(z.Node.Zone, z.Node.DamageCount(), z.Node.MaxSeverity(), z.Components)).ToList();
        var damages = zones.SelectMany(z => z.Components).SelectMany(c => c.Damages).ToList();
        return new InspectionReportModel(_inspectionId, _kind, zones, damages.Count, damages.Count(d => d.IsNew), zones.Count == 0 ? 0 : zones.Max(z => z.MaxSeverity));
    }
}
