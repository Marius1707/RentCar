using NSubstitute;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Maintenance.Application;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Contracts;
using RentCar.Shared.Results;
using RentCar.Tests.Maintenance;
using static RentCar.Tests.Inspections.InspectionTestData;

namespace RentCar.Tests.Inspections;

/// <summary>Backend added for the mechanic's tablet (frontend step 3): the day's agenda, the estimate breakdown, the "mine" filters.</summary>
public sealed class MechanicPortalBackendTests
{
    private static BookingInfo Booking(Guid id, Guid partnerId, DateTime pickupAt, DateTime returnAt, string status = "Confirmed") =>
        new(id, partnerId, CustomerId, VehicleId, status, pickupAt, returnAt, [], null, null);

    [Fact]
    public async Task The_agenda_lists_the_days_pickups_returns_with_the_overdue_ones_and_open_quality_checks_of_the_company()
    {
        var h = new InspectionsHarness();
        var pickupToday = Guid.NewGuid();
        var otherCompany = Guid.NewGuid();
        h.Bookings.ListConfirmedPickingUpAsync(default, default).ReturnsForAnyArgs([
            Booking(pickupToday, PartnerId, Now.AddHours(5), Now.AddDays(3)),
            Booking(Guid.NewGuid(), otherCompany, Now.AddHours(2), Now.AddDays(1)),
        ]);
        // The harness booking was due back an hour ago (overdue) and its return inspection is started.
        h.Bookings.ListActiveReturningBeforeAsync(default).ReturnsForAnyArgs([
            Booking(BookingId, PartnerId, Now.AddDays(-3), Now.AddHours(-1), "Active"),
        ]);
        var started = h.DraftReturn();
        var check = Ok(await h.Workflow.CreateAsync(new CreateInspectionRequest(InspectionKind.Maintenance, null, VehicleId, "Control de calitate WO-1")));

        var agenda = await new InspectionAgendaService(h.Repository, h.Bookings, h.Fleet, h.Customers, h.Clock).GetAsync(PartnerId, null);

        Assert.Equal(h.Clock.Today, agenda.Date);
        Assert.Equal([InspectionKind.Return, InspectionKind.Maintenance, InspectionKind.Pickup], agenda.Items.Select(i => i.Kind));
        var ret = agenda.Items[0];
        Assert.True(ret.IsOverdue);
        Assert.Equal((started.Id, InspectionStatus.Draft), (ret.InspectionId, ret.InspectionStatus));
        Assert.Equal(("ABC 123", "Skoda Octavia", "Ion Popescu"), (ret.RegistrationNumber, ret.Vehicle, ret.CustomerName));
        Assert.Equal((check.Id, "Control de calitate WO-1"), (agenda.Items[1].InspectionId, agenda.Items[1].Reason));
        var pickup = agenda.Items[2];
        Assert.Equal((pickupToday, (Guid?)null, false), (pickup.BookingId!.Value, pickup.InspectionId, pickup.IsOverdue));
    }

    [Fact]
    public async Task The_agenda_is_scoped_to_the_mechanics_company_and_closed_to_clients()
    {
        var inner = Substitute.For<IInspectionApi>();
        inner.GetAgendaAsync(default, default).ReturnsForAnyArgs(Result.Success(new InspectionAgendaDto(new DateOnly(2026, 11, 30), [])));

        Assert.True((await new TenantInspectionApiProxy(inner, TestCurrentUser.Mechanic(PartnerId)).GetAgendaAsync(Guid.NewGuid(), null)).IsSuccess);
        await inner.Received(1).GetAgendaAsync(PartnerId, null, Arg.Any<CancellationToken>());

        var client = await new TenantInspectionApiProxy(inner, TestCurrentUser.Client()).GetAgendaAsync(null, null);
        Assert.Equal("Inspections.Forbidden", client.Error.Code);
    }

    [Fact]
    public async Task The_mechanic_estimate_keeps_the_parts_and_labour_breakdown_and_the_amount_must_be_their_sum()
    {
        var h = new InspectionsHarness();
        h.CompletedPickup();
        var ret = h.DraftReturn();
        Ok(await h.Workflow.AddDamageAsync(ret.Id, new AddDamageRequest(VehicleZone.Front, VehicleComponent.Hood, DamageType.Dent, 3, "lovitură", null)));
        Ok(await h.Workflow.RecordReadingsAsync(ret.Id, new ReadingsRequest(10_300, 100, true, null)));
        Ok(await h.Workflow.CompleteAsync(ret.Id));
        var damageCase = h.Repository.Cases.Single();

        Assert.Equal("Inspections.InvalidAmount", (await h.Cases.EstimateAsync(damageCase.Id, new EstimateRequest(1000m, null, 600m, 300m))).Error.Code);
        Ok(await h.Cases.EstimateAsync(damageCase.Id, new EstimateRequest(900m, "Capotă îndreptată", 600m, 300m)));

        var dto = damageCase.ToDto();
        Assert.Equal((900m, 600m, 300m, DamageCaseStatus.Estimated), (dto.EstimatedCost!.Value, dto.EstimatedPartsCost!.Value, dto.EstimatedLaborCost!.Value, dto.Status));

        // A revision without a breakdown clears the old one.
        Ok(await h.Cases.EstimateAsync(damageCase.Id, new EstimateRequest(750m, null)));
        Assert.Equal((750m, (decimal?)null, (decimal?)null), (damageCase.EstimatedCost!.Value, damageCase.EstimatedPartsCost, damageCase.EstimatedLaborCost));
    }

    [Fact]
    public void The_estimate_validator_rejects_a_breakdown_that_does_not_add_up()
    {
        var validator = new EstimateRequestValidator();

        Assert.True(validator.Validate(new EstimateRequest(900m, null, 600m, 300m)).IsValid);
        Assert.True(validator.Validate(new EstimateRequest(450m, null, null, 450m)).IsValid);
        Assert.True(validator.Validate(new EstimateRequest(900m, null)).IsValid);
        Assert.False(validator.Validate(new EstimateRequest(1000m, null, 600m, 300m)).IsValid);
        Assert.False(validator.Validate(new EstimateRequest(100m, null, -100m, 200m)).IsValid);
    }

    [Fact]
    public async Task The_inspection_filter_finds_the_inspections_of_an_inspector()
    {
        var h = new InspectionsHarness();
        var mine = h.DraftReturn(); // created by the harness mechanic
        h.Repository.Inspections.Add(new Modules.Inspections.Domain.Creation.MaintenanceInspectionCreator()
            .CreateInspection(Request() with { InspectorId = Guid.NewGuid() }, Now));

        var found = await h.Repository.ListAsync(new InspectionFilter(InspectorId: ((RentCar.Shared.Auth.ICurrentUser)h.CurrentUser).UserId));

        Assert.Equal(mine.Id, Assert.Single(found).Id);
    }

    [Fact]
    public async Task The_work_order_filter_finds_the_orders_assigned_to_a_mechanic()
    {
        var h = new MaintenanceHarness();
        var (assigned, _) = MaintenanceHarness.TestOk(await h.WorkOrders.CreateAsync(new CreateWorkOrderRequest(WorkOrderKind.Repair, MaintenanceHarness.VehicleId, "Frâne", null, null, null, null, null)));
        MaintenanceHarness.TestOk(await h.WorkOrders.AssignAsync(assigned.Id, new AssignmentRequest(null, MaintenanceHarness.MechanicId, null)));
        MaintenanceHarness.TestOk(await h.WorkOrders.CreateAsync(new CreateWorkOrderRequest(WorkOrderKind.Repair, MaintenanceHarness.VehicleId, "Lumini", null, null, null, null, null)));

        var mine = await h.Repository.ListWorkOrdersAsync(new WorkOrderFilter(MechanicId: MaintenanceHarness.MechanicId));
        var all = await h.Repository.ListWorkOrdersAsync(new WorkOrderFilter(PartnerId: MaintenanceHarness.PartnerId));

        Assert.Equal(assigned.Id, Assert.Single(mine).Id);
        Assert.Equal(2, all.Count);
    }
}
