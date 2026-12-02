namespace RentCar.Modules.Partners.Domain.Structure;

public enum OrganizationNodeKind
{
    Partner,
    Location,
    Vehicle
}

/// <summary>
/// COMPOSITE pattern (spec §12, #6) — Component: Company → Locations → Vehicles.
/// Clients call the same operations on any node (a whole company, one branch or one vehicle)
/// and get a result computed uniformly over the subtree.
/// </summary>
public abstract class OrganizationNode(Guid id, string name)
{
    public Guid Id { get; } = id;

    public string Name { get; } = name;

    public abstract OrganizationNodeKind Kind { get; }

    public virtual IReadOnlyList<OrganizationNode> Children => [];

    /// <summary>Number of vehicles in this subtree.</summary>
    public abstract int VehicleCount();

    /// <summary>Number of vehicles currently available in this subtree.</summary>
    public abstract int AvailableVehicleCount();

    /// <summary>Passenger capacity (total seats) in this subtree.</summary>
    public abstract int SeatCapacity();
}

/// <summary>Composite: a node that only aggregates its children.</summary>
public abstract class CompositeNode(Guid id, string name) : OrganizationNode(id, name)
{
    private readonly List<OrganizationNode> _children = [];

    public override IReadOnlyList<OrganizationNode> Children => _children;

    public void Add(OrganizationNode child) => _children.Add(child);

    public override int VehicleCount() => _children.Sum(c => c.VehicleCount());

    public override int AvailableVehicleCount() => _children.Sum(c => c.AvailableVehicleCount());

    public override int SeatCapacity() => _children.Sum(c => c.SeatCapacity());
}

/// <summary>Composite root: the rental company.</summary>
public sealed class PartnerNode(Guid id, string name) : CompositeNode(id, name)
{
    public override OrganizationNodeKind Kind => OrganizationNodeKind.Partner;
}

/// <summary>Composite: a branch, containing vehicles.</summary>
public sealed class LocationNode(Guid id, string name) : CompositeNode(id, name)
{
    public override OrganizationNodeKind Kind => OrganizationNodeKind.Location;
}

/// <summary>Leaf: one vehicle (data comes from Fleet through <c>IFleetDirectory</c>).</summary>
public sealed class VehicleNode(Guid id, string name, int seats, bool isAvailable) : OrganizationNode(id, name)
{
    public override OrganizationNodeKind Kind => OrganizationNodeKind.Vehicle;

    public int Seats { get; } = seats;

    public bool IsAvailable { get; } = isAvailable;

    public override int VehicleCount() => 1;

    public override int AvailableVehicleCount() => IsAvailable ? 1 : 0;

    public override int SeatCapacity() => Seats;
}
