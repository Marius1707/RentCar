using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Inspections.Domain.Tree;
using static RentCar.Tests.Inspections.InspectionTestData;

namespace RentCar.Tests.Inspections;

/// <summary>COMPOSITE (calculations on the tree) and the three VISITORs.</summary>
public sealed class InspectionTreeAndVisitorTests
{
    private static ZoneNode Zone(VehicleNode tree, VehicleZone zone) => tree.Zones.Single(z => z.Zone == zone);

    private static ComponentNode Component(VehicleNode tree, VehicleZone zone, VehicleComponent component) =>
        Zone(tree, zone).Components.Single(c => c.Component == component);

    // ---- Composite ----

    [Fact]
    public void The_sketch_has_every_zone_and_component_of_the_layout()
    {
        var tree = Pickup().Tree();

        Assert.Equal(["Front", "Rear", "Left", "Right", "Roof", "Interior"], tree.Zones.Select(z => z.Zone.ToString()));
        Assert.Equal(VehicleLayout.Components[VehicleZone.Left].Count, Zone(tree, VehicleZone.Left).Components.Count);
        Assert.Contains(Zone(tree, VehicleZone.Front).Components, c => c.Component == VehicleComponent.Windshield);
        Assert.Equal(0, tree.DamageCount());
        Assert.Equal(0, tree.MaxSeverity());
    }

    [Fact]
    public void Damage_count_and_max_severity_are_the_same_question_at_every_level()
    {
        var inspection = Pickup();
        Add(inspection, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 1);
        Add(inspection, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Dent, 3);
        Add(inspection, VehicleZone.Left, VehicleComponent.FrontDoor, DamageType.Scratch, 2);
        Add(inspection, VehicleZone.Front, VehicleComponent.Windshield, DamageType.Crack, 4);

        var tree = inspection.Tree();
        IInspectionNode vehicle = tree, left = Zone(tree, VehicleZone.Left), mirror = Component(tree, VehicleZone.Left, VehicleComponent.Mirror);

        Assert.Equal((4, 4), (vehicle.DamageCount(), vehicle.MaxSeverity()));
        Assert.Equal((3, 3), (left.DamageCount(), left.MaxSeverity()));
        Assert.Equal((2, 3), (mirror.DamageCount(), mirror.MaxSeverity()));
        Assert.Equal((0, 0), (Zone(tree, VehicleZone.Roof).DamageCount(), Zone(tree, VehicleZone.Roof).MaxSeverity()));
        Assert.Equal((1, 3), (mirror.Children[1].DamageCount(), mirror.Children[1].MaxSeverity())); // a leaf answers too
    }

    [Fact]
    public void New_damages_are_the_ones_the_pickup_did_not_have_or_had_lighter()
    {
        var pickup = Pickup();
        Add(pickup, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 2, "zgârietură veche");
        Add(pickup, VehicleZone.Rear, VehicleComponent.RearBumper, DamageType.Dent, 3, "lovitură veche");

        var ret = Return();
        Add(ret, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 2, "aceeași zgârietură");   // same → not new
        Add(ret, VehicleZone.Rear, VehicleComponent.RearBumper, DamageType.Dent, 4, "lovitura s-a agravat"); // worse → new
        Add(ret, VehicleZone.Rear, VehicleComponent.RearBumper, DamageType.Scratch, 1, "alt tip");          // other type → new
        Add(ret, VehicleZone.Right, VehicleComponent.Mirror, DamageType.Scratch, 2, "cealaltă oglindă");    // other zone → new

        var newDamages = ret.Tree().NewDamagesComparedTo(pickup.Tree());

        Assert.Equal(["lovitura s-a agravat", "alt tip", "cealaltă oglindă"], newDamages.Select(d => d.Description));
        // The same question on one zone only
        Assert.Single(Zone(ret.Tree(), VehicleZone.Right).NewDamagesComparedTo(Zone(pickup.Tree(), VehicleZone.Right)));
        Assert.Empty(Zone(ret.Tree(), VehicleZone.Left).NewDamagesComparedTo(Zone(pickup.Tree(), VehicleZone.Left)));
    }

    [Fact]
    public void Without_a_pickup_every_damage_is_new_and_a_lighter_damage_than_at_pickup_is_not()
    {
        var pickup = Pickup();
        Add(pickup, VehicleZone.Front, VehicleComponent.Hood, DamageType.Dent, 4);
        var ret = Return();
        Add(ret, VehicleZone.Front, VehicleComponent.Hood, DamageType.Dent, 2);

        Assert.Single(ret.Tree().NewDamagesComparedTo(null));
        Assert.Empty(ret.Tree().NewDamagesComparedTo(pickup.Tree()));
    }

    // ---- Visitors ----

    [Fact]
    public void Cost_estimation_visitor_uses_type_component_and_severity_of_the_rate_card()
    {
        var inspection = Return();
        Add(inspection, VehicleZone.Front, VehicleComponent.Windshield, DamageType.Crack, 4); // 1500 × 1.5 × 1.6 = 3600
        Add(inspection, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 1);    // 300 × 0.6 × 0.5 = 90
        Add(inspection, VehicleZone.Left, VehicleComponent.Sill, DamageType.Dent, 3);         // 800 × 1 (not listed) × 1.0 = 800

        var visitor = new DamageCostEstimationVisitor(DamageRateCard.CreateDefault(PartnerId));
        inspection.Tree().Accept(visitor);

        Assert.Equal([90m, 800m, 3600m], visitor.Lines.Select(l => l.Cost).Order());
        Assert.Equal(4490m, visitor.Total);
        Assert.Equal("MDL", visitor.Currency);
    }

    [Fact]
    public void Cost_estimation_follows_the_company_rate_card_and_can_be_limited_to_some_damages()
    {
        var inspection = Return();
        var crack = Add(inspection, VehicleZone.Front, VehicleComponent.Windshield, DamageType.Crack, 3);
        Add(inspection, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 1);
        var card = DamageRateCard.CreateDefault(PartnerId);
        Ok(card.Update("EUR", new Dictionary<DamageType, decimal> { [DamageType.Scratch] = 10, [DamageType.Dent] = 20, [DamageType.Crack] = 100, [DamageType.Missing] = 50 },
            new Dictionary<VehicleComponent, decimal> { [VehicleComponent.Windshield] = 2m }, [1m, 1m, 1.5m, 2m, 3m]));

        var visitor = new DamageCostEstimationVisitor(card, d => d.DamageId == crack.Id);
        inspection.Tree().Accept(visitor);

        Assert.Equal(300m, Assert.Single(visitor.Lines).Cost); // 100 × 2 × 1.5
        Assert.Equal("EUR", visitor.Currency);
        Assert.Equal("Inspections.InvalidRates", card.Update("EUR", new Dictionary<DamageType, decimal>(), new Dictionary<VehicleComponent, decimal>(), [1, 1, 1, 1, 1]).Error.Code);
    }

    [Fact]
    public void Detection_visitor_finds_the_same_new_damages_as_the_composite_operation()
    {
        var pickup = Pickup();
        Add(pickup, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 2);
        var ret = Return();
        Add(ret, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 2);
        var dent = Add(ret, VehicleZone.Roof, VehicleComponent.RoofPanel, DamageType.Dent, 3);

        var visitor = new NewDamageDetectionVisitor(pickup.Tree());
        ret.Tree().Accept(visitor);

        Assert.Equal([dent.Id], visitor.NewDamageIds);
        Assert.Equal(visitor.NewDamages.Select(d => d.DamageId), ret.Tree().NewDamagesComparedTo(pickup.Tree()).Select(d => d.DamageId));
    }

    [Fact]
    public void Report_visitor_collects_every_zone_only_the_damaged_components_and_the_totals()
    {
        var ret = Return();
        var dent = Add(ret, VehicleZone.Roof, VehicleComponent.RoofPanel, DamageType.Dent, 3, "grindină");
        Add(ret, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 1, "veche");
        Completed(ret, mileage: 10_200, newIds: new HashSet<Guid> { dent.Id });

        var visitor = new InspectionReportVisitor();
        ret.Tree().Accept(visitor);
        var report = visitor.Result();

        Assert.Equal(ret.Id, report.InspectionId);
        Assert.Equal(InspectionKind.Return, report.Kind);
        Assert.Equal(6, report.Zones.Count);
        Assert.Equal((2, 1, 3), (report.TotalDamages, report.NewDamages, report.MaxSeverity));
        var roof = report.Zones.Single(z => z.Zone == VehicleZone.Roof);
        Assert.Equal(VehicleComponent.RoofPanel, Assert.Single(roof.Components).Component);
        Assert.True(Assert.Single(roof.Components[0].Damages).IsNew);
        Assert.Empty(report.Zones.Single(z => z.Zone == VehicleZone.Interior).Components);
    }
}
