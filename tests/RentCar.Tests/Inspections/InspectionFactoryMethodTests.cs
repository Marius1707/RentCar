using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Inspections.Domain.Creation;
using static RentCar.Tests.Inspections.InspectionTestData;

namespace RentCar.Tests.Inspections;

/// <summary>FACTORY METHOD: each creator produces its inspection with its own checklist.</summary>
public sealed class InspectionFactoryMethodTests
{
    private static IReadOnlyList<string> Codes(Inspection i) => i.Checklist.Select(c => c.Code).ToList();

    [Fact]
    public void Pickup_creator_makes_a_pickup_inspection_with_equipment_documents_and_initial_condition()
    {
        InspectionCreator creator = new PickupInspectionCreator();

        var inspection = creator.CreateInspection(Request(), Now);

        var pickup = Assert.IsType<PickupInspection>(inspection);
        Assert.Equal(InspectionKind.Pickup, pickup.Kind);
        Assert.Equal(InspectionStatus.Draft, pickup.Status);
        Assert.Equal((BookingId, CustomerId, VehicleId, PartnerId), (pickup.BookingId!.Value, pickup.CustomerId!.Value, pickup.VehicleId, pickup.PartnerId));
        Assert.Contains("EQ_TRIANGLE", Codes(pickup));
        Assert.Contains("EQ_FIRST_AID", Codes(pickup));
        Assert.Contains("DOC_RCA", Codes(pickup));
        Assert.Contains("COND_DASHBOARD", Codes(pickup));
        Assert.Contains(pickup.Checklist, c => c.Category == ChecklistCategory.Documents);
        Assert.Contains(pickup.Checklist, c => c.Category == ChecklistCategory.Condition);
        Assert.DoesNotContain(pickup.Checklist, c => c.Category == ChecklistCategory.Return);
        Assert.All(pickup.Checklist, c => Assert.Equal(ChecklistResult.NotChecked, c.Result));
    }

    [Fact]
    public void Return_creator_adds_fuel_km_cleanliness_and_comparison_with_the_pickup()
    {
        InspectionCreator creator = new ReturnInspectionCreator();

        var inspection = creator.CreateInspection(Request(pickup: new PickupReference(Guid.NewGuid(), 10_000, 100)), Now);

        var ret = Assert.IsType<ReturnInspection>(inspection);
        Assert.Equal(InspectionKind.Return, ret.Kind);
        Assert.Equal(10_000, ret.PickupMileage);
        Assert.Contains(ChecklistCodes.FuelLevel, Codes(ret));
        Assert.Contains(ChecklistCodes.Mileage, Codes(ret));
        Assert.Contains(ChecklistCodes.Cleanliness, Codes(ret));
        Assert.Contains(ChecklistCodes.NoNewDamage, Codes(ret));
        Assert.Contains("EQ_TRIANGLE", Codes(ret)); // equipment checked again
        Assert.DoesNotContain("DOC_RCA", Codes(ret));
    }

    [Fact]
    public void Maintenance_creator_makes_a_technical_inspection_without_booking_or_client()
    {
        var inspection = new MaintenanceInspectionCreator().CreateInspection(
            Request() with { BookingId = null, CustomerId = null, Reason = "Revizie 30 000 km" }, Now);

        var maintenance = Assert.IsType<MaintenanceInspection>(inspection);
        Assert.Null(maintenance.BookingId);
        Assert.Null(maintenance.CustomerId);
        Assert.Equal("Revizie 30 000 km", maintenance.Reason);
        Assert.All(maintenance.Checklist, c => Assert.Contains(c.Category, new[] { ChecklistCategory.Technical, ChecklistCategory.Documents }));
        Assert.Contains("TECH_BRAKES", Codes(maintenance));
    }

    [Fact]
    public void Booked_equipment_extras_are_checked_but_services_are_not()
    {
        var inspection = new PickupInspectionCreator().CreateInspection(
            Request(extras: [ExtraType.ChildSeat, ExtraType.Gps, ExtraType.FullInsurance, ExtraType.UnlimitedKm]), Now);

        Assert.Contains("EXTRA_CHILDSEAT", Codes(inspection));
        Assert.Contains("EXTRA_GPS", Codes(inspection));
        Assert.DoesNotContain("EXTRA_FULLINSURANCE", Codes(inspection));
        Assert.DoesNotContain("EXTRA_UNLIMITEDKM", Codes(inspection));
    }

    [Fact]
    public void An_electric_car_is_checked_for_battery_instead_of_fuel()
    {
        var electric = new ReturnInspectionCreator().CreateInspection(Request(FuelType.Electric), Now);
        var diesel = new ReturnInspectionCreator().CreateInspection(Request(FuelType.Diesel), Now);

        Assert.Equal(EnergySource.Battery, electric.EnergySource);
        Assert.Contains("baterie", electric.Checklist.Single(c => c.Code == ChecklistCodes.FuelLevel).Label);
        Assert.Contains("combustibil", diesel.Checklist.Single(c => c.Code == ChecklistCodes.FuelLevel).Label);
    }

    [Fact]
    public void Pickup_and_return_need_a_booking()
    {
        Assert.Throws<ArgumentException>(() => new PickupInspectionCreator().CreateInspection(Request() with { BookingId = null }, Now));
        Assert.Throws<ArgumentException>(() => new ReturnInspectionCreator().CreateInspection(Request() with { CustomerId = null }, Now));
    }

    [Fact]
    public void Provider_picks_the_creator_of_the_kind()
    {
        var provider = new InspectionCreatorProvider([new PickupInspectionCreator(), new ReturnInspectionCreator(), new MaintenanceInspectionCreator()]);

        Assert.IsType<ReturnInspectionCreator>(provider.For(InspectionKind.Return));
        Assert.IsType<MaintenanceInspectionCreator>(provider.For(InspectionKind.Maintenance));
        Assert.Throws<InvalidOperationException>(() => new InspectionCreatorProvider([]).For(InspectionKind.Pickup));
    }

    [Fact]
    public void Return_checklist_is_answered_from_the_readings_at_completion()
    {
        var ret = Return(new PickupReference(null, 10_000, 100));
        Add(ret, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Crack, 2);
        Ok(ret.RecordReadings(10_450, 70, isClean: false, notes: null));

        Ok(ret.Complete(ret.Damages.Select(d => d.Id).ToHashSet(), 4, null, Now));

        var items = ret.Checklist.ToDictionary(c => c.Code);
        Assert.Equal(ChecklistResult.NotOk, items[ChecklistCodes.FuelLevel].Result);
        Assert.Contains("30%", items[ChecklistCodes.FuelLevel].Note);
        Assert.Contains("450 km", items[ChecklistCodes.Mileage].Note);
        Assert.Equal(ChecklistResult.NotOk, items[ChecklistCodes.Cleanliness].Result);
        Assert.Equal(ChecklistResult.NotOk, items[ChecklistCodes.NoNewDamage].Result);
        Assert.Equal((450, 30), (((ReturnInspection)ret).DrivenKm!.Value, ((ReturnInspection)ret).MissingFuelPercent));
    }

    [Fact]
    public void Draft_rules_readings_damages_and_completion()
    {
        var ret = Return(new PickupReference(null, 10_000, 100));

        Assert.Equal("Inspections.MileageBelowPickup", ret.RecordReadings(9_999, 100, true, null).Error.Code);
        Assert.Equal("Inspections.ComponentNotInZone", ret.AddDamage(VehicleZone.Roof, VehicleComponent.Mirror, DamageType.Dent, 2, "x", [], Now).Error.Code);
        Assert.Equal("Inspections.InvalidSeverity", ret.AddDamage(VehicleZone.Left, VehicleComponent.Mirror, DamageType.Dent, 6, "x", [], Now).Error.Code);
        Assert.Equal("Inspections.UnknownChecklistItem", ret.AnswerChecklist("NOPE", ChecklistResult.Ok, null).Error.Code);
        Assert.Equal("Inspections.ReadingsMissing", ret.Complete(new HashSet<Guid>(), 4, null, Now).Error.Code);

        Completed(ret, mileage: 10_100);
        Assert.Equal("Inspections.NotEditable", ret.RecordReadings(10_200, 100, true, null).Error.Code);
        Assert.Equal("Inspections.NotEditable", ret.AddDamage(VehicleZone.Left, VehicleComponent.Mirror, DamageType.Dent, 2, "x", [], Now).Error.Code);
        Assert.NotNull(ret.ContentHash);
        Assert.Single(ret.DomainEvents.OfType<VehicleInspectedIntegrationEvent>(), e => e.Mileage == 10_100 && e.Kind == InspectionKind.Return);
    }
}
