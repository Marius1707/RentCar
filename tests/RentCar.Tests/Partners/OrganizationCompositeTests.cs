using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Modules.Partners.Domain.Structure;
using RentCar.Shared.Contracts;

namespace RentCar.Tests.Partners;

public sealed class OrganizationCompositeTests
{
    [Fact]
    public void Leaf_reports_itself()
    {
        var leaf = new VehicleNode(Guid.NewGuid(), "Golf", seats: 5, isAvailable: true);

        Assert.Equal(1, leaf.VehicleCount());
        Assert.Equal(1, leaf.AvailableVehicleCount());
        Assert.Equal(5, leaf.SeatCapacity());
        Assert.Empty(leaf.Children);
    }

    [Fact]
    public void Totals_are_computed_uniformly_over_the_tree()
    {
        var partner = CreatePartner(out var chisinau, out var balti);
        var vehicles = new[]
        {
            Vehicle(partner, chisinau, seats: 5, available: true),
            Vehicle(partner, chisinau, seats: 7, available: false),
            Vehicle(partner, chisinau, seats: 5, available: true),
            Vehicle(partner, balti, seats: 9, available: true),
        };

        var root = OrganizationTreeBuilder.Build(partner, vehicles);

        // Company level
        Assert.Equal(OrganizationNodeKind.Partner, root.Kind);
        Assert.Equal(4, root.VehicleCount());
        Assert.Equal(3, root.AvailableVehicleCount());
        Assert.Equal(26, root.SeatCapacity());

        // Location level — same operations, same meaning
        var chisinauNode = root.Children.Single(c => c.Id == chisinau);
        Assert.Equal(OrganizationNodeKind.Location, chisinauNode.Kind);
        Assert.Equal(3, chisinauNode.VehicleCount());
        Assert.Equal(2, chisinauNode.AvailableVehicleCount());
        Assert.Equal(17, chisinauNode.SeatCapacity());

        var baltiNode = root.Children.Single(c => c.Id == balti);
        Assert.Equal(1, baltiNode.VehicleCount());
        Assert.Equal(9, baltiNode.SeatCapacity());
    }

    [Fact]
    public void Every_composite_equals_the_sum_of_its_children()
    {
        var partner = CreatePartner(out var chisinau, out var balti);
        var vehicles = Enumerable.Range(0, 10)
            .Select(i => Vehicle(partner, i % 3 == 0 ? balti : chisinau, seats: 4 + i % 4, available: i % 2 == 0))
            .ToList();

        var root = OrganizationTreeBuilder.Build(partner, vehicles);

        AssertSumOfChildren(root);
        Assert.Equal(vehicles.Count, root.VehicleCount());
        Assert.Equal(vehicles.Sum(v => v.Seats), root.SeatCapacity());
    }

    [Fact]
    public void Company_without_vehicles_has_empty_locations_and_zero_totals()
    {
        var partner = CreatePartner(out _, out _);

        var root = OrganizationTreeBuilder.Build(partner, []);

        Assert.Equal(2, root.Children.Count);
        Assert.All(root.Children, l => Assert.Empty(l.Children));
        Assert.Equal(0, root.VehicleCount());
        Assert.Equal(0, root.SeatCapacity());
    }

    [Fact]
    public void Vehicle_at_unknown_location_is_still_counted_under_Unassigned()
    {
        var partner = CreatePartner(out var chisinau, out _);
        var vehicles = new[]
        {
            Vehicle(partner, chisinau, 5, true),
            Vehicle(partner, Guid.NewGuid(), 5, true),
        };

        var root = OrganizationTreeBuilder.Build(partner, vehicles);

        Assert.Equal(2, root.VehicleCount());
        var unassigned = root.Children.Single(c => c.Id == OrganizationTreeBuilder.UnassignedLocationId);
        Assert.Equal(1, unassigned.VehicleCount());
    }

    [Fact]
    public void Vehicles_of_another_company_are_ignored()
    {
        var partner = CreatePartner(out var chisinau, out _);
        var foreign = new FleetVehicleInfo(Guid.NewGuid(), Guid.NewGuid(), chisinau, "X 1", "Make", "Model", VehicleClass.Economy, 5, true);

        var root = OrganizationTreeBuilder.Build(partner, [foreign]);

        Assert.Equal(0, root.VehicleCount());
    }

    private static void AssertSumOfChildren(OrganizationNode node)
    {
        if (node.Children.Count == 0)
        {
            return;
        }

        Assert.Equal(node.Children.Sum(c => c.VehicleCount()), node.VehicleCount());
        Assert.Equal(node.Children.Sum(c => c.AvailableVehicleCount()), node.AvailableVehicleCount());
        Assert.Equal(node.Children.Sum(c => c.SeatCapacity()), node.SeatCapacity());

        foreach (var child in node.Children)
        {
            AssertSumOfChildren(child);
        }
    }

    private static Partner CreatePartner(out Guid chisinauId, out Guid baltiId)
    {
        var partner = Partner.Register("Auto Rent SRL", "1003600012345", "office@autorent.md", "+37322000000", null, null);
        chisinauId = partner.AddLocation(Location("Chișinău Centru", "Chișinău")).Value.Id;
        baltiId = partner.AddLocation(Location("Bălți", "Bălți")).Value.Id;
        return partner;
    }

    private static LocationDetails Location(string name, string city) =>
        new(name, "Str. Exemplu 1", city, "MD", null, null, null, []);

    private static FleetVehicleInfo Vehicle(Partner partner, Guid locationId, int seats, bool available) =>
        new(Guid.NewGuid(), partner.Id, locationId, $"ABC {Guid.NewGuid().ToString()[..6]}", "Dacia", "Logan", VehicleClass.Economy, seats, available);
}
