namespace RentCar.Modules.Inspections.Domain.Tree;

/// <summary>
/// COMPOSITE (spec §12, #6): the vehicle sketch as a tree — vehicle → zones → components → damages. Groups and
/// damages answer the same questions (number of damages, maximum severity, new damages compared with another
/// inspection), so a caller can ask them of the whole car, one zone or one component alike.
/// </summary>
public interface IInspectionNode
{
    /// <summary>Identifies the node among its siblings, the same in every inspection of a vehicle (e.g. "Left/Mirror").</summary>
    string Key { get; }

    string Label { get; }

    IReadOnlyList<IInspectionNode> Children { get; }

    int DamageCount();

    /// <summary>0 when there is no damage.</summary>
    int MaxSeverity();

    /// <summary>
    /// Damages under this node that <paramref name="counterpart"/> (the same node in another inspection, e.g. the pickup)
    /// does not have: missing there, or there with a lower severity or another type.
    /// </summary>
    IReadOnlyList<DamageNode> NewDamagesComparedTo(IInspectionNode? counterpart);

    /// <summary>VISITOR entry point.</summary>
    void Accept(IInspectionVisitor visitor);
}

/// <summary>The composite part: a node made of other nodes.</summary>
public abstract class InspectionNodeGroup(string key, string label, IReadOnlyList<IInspectionNode> children) : IInspectionNode
{
    public string Key { get; } = key;

    public string Label { get; } = label;

    public IReadOnlyList<IInspectionNode> Children { get; } = children;

    public int DamageCount() => Children.Sum(c => c.DamageCount());

    public int MaxSeverity() => Children.Count == 0 ? 0 : Children.Max(c => c.MaxSeverity());

    /// <summary>Each child is compared with the child of the same key in the counterpart.</summary>
    public virtual IReadOnlyList<DamageNode> NewDamagesComparedTo(IInspectionNode? counterpart) =>
        Children.SelectMany(c => c.NewDamagesComparedTo(counterpart?.Children.FirstOrDefault(o => o.Key == c.Key))).ToList();

    public abstract void Accept(IInspectionVisitor visitor);

    protected void AcceptChildren(IInspectionVisitor visitor)
    {
        foreach (var child in Children)
        {
            child.Accept(visitor);
        }
    }
}

public sealed class VehicleNode(Guid vehicleId, Guid inspectionId, InspectionKind kind, IReadOnlyList<ZoneNode> zones)
    : InspectionNodeGroup("Vehicle", "Vehicul", zones)
{
    public Guid VehicleId { get; } = vehicleId;

    public Guid InspectionId { get; } = inspectionId;

    public InspectionKind Kind { get; } = kind;

    public IReadOnlyList<ZoneNode> Zones { get; } = zones;

    public override void Accept(IInspectionVisitor visitor)
    {
        visitor.VisitVehicle(this);
        AcceptChildren(visitor);
    }
}

public sealed class ZoneNode(VehicleZone zone, IReadOnlyList<ComponentNode> components)
    : InspectionNodeGroup(zone.ToString(), zone.ToString(), components)
{
    public VehicleZone Zone { get; } = zone;

    public IReadOnlyList<ComponentNode> Components { get; } = components;

    public override void Accept(IInspectionVisitor visitor)
    {
        visitor.VisitZone(this);
        AcceptChildren(visitor);
    }
}

public sealed class ComponentNode(VehicleZone zone, VehicleComponent component, IReadOnlyList<DamageNode> damages)
    : InspectionNodeGroup($"{zone}/{component}", component.ToString(), damages)
{
    public VehicleZone Zone { get; } = zone;

    public VehicleComponent Component { get; } = component;

    public IReadOnlyList<DamageNode> Damages { get; } = damages;

    /// <summary>Damages have no stable key across inspections: each one is matched against the whole counterpart component.</summary>
    public override IReadOnlyList<DamageNode> NewDamagesComparedTo(IInspectionNode? counterpart) =>
        Damages.SelectMany(d => d.NewDamagesComparedTo(counterpart)).ToList();

    public override void Accept(IInspectionVisitor visitor)
    {
        visitor.VisitComponent(this);
        AcceptChildren(visitor);
    }
}

/// <summary>The leaf: one damage.</summary>
public sealed class DamageNode(Guid damageId, VehicleZone zone, VehicleComponent component, DamageType type, int severity, string description, bool isNew, int photoCount)
    : IInspectionNode
{
    public Guid DamageId { get; } = damageId;

    public VehicleZone Zone { get; } = zone;

    public VehicleComponent Component { get; } = component;

    public DamageType Type { get; } = type;

    public int Severity { get; } = severity;

    public string Description { get; } = description;

    public bool IsNew { get; } = isNew;

    public int PhotoCount { get; } = photoCount;

    public string Key => DamageId.ToString();

    public string Label => $"{Type} {Severity}/5 – {Description}";

    public IReadOnlyList<IInspectionNode> Children => [];

    public int DamageCount() => 1;

    public int MaxSeverity() => Severity;

    /// <summary><paramref name="counterpart"/> is the same component in the other inspection; it covers this damage if it has one of the same type, at least as severe.</summary>
    public IReadOnlyList<DamageNode> NewDamagesComparedTo(IInspectionNode? counterpart) =>
        DamageMatching.IsCoveredBy(this, counterpart?.Children.OfType<DamageNode>() ?? []) ? [] : [this];

    public void Accept(IInspectionVisitor visitor) => visitor.VisitDamage(this);
}

/// <summary>The one rule for "the same damage was already there" (used by the composite and by the detection visitor).</summary>
public static class DamageMatching
{
    public static bool IsCoveredBy(DamageNode damage, IEnumerable<DamageNode> earlier) =>
        earlier.Any(e => e.Zone == damage.Zone && e.Component == damage.Component && e.Type == damage.Type && e.Severity >= damage.Severity);
}

/// <summary>Builds the full sketch (every zone and component of the layout) with the inspection's damages on it.</summary>
public static class InspectionTreeBuilder
{
    public static VehicleNode Build(Inspection inspection) =>
        new(inspection.VehicleId, inspection.Id, inspection.Kind,
            VehicleLayout.Components.Select(zone => new ZoneNode(zone.Key,
                zone.Value.Select(component => new ComponentNode(zone.Key, component,
                    inspection.Damages
                        .Where(d => d.Zone == zone.Key && d.Component == component)
                        .OrderBy(d => d.RecordedAt)
                        .Select(d => new DamageNode(d.Id, d.Zone, d.Component, d.Type, d.Severity, d.Description, d.IsNew, d.Photos.Count))
                        .ToList())).ToList())).ToList());
}
