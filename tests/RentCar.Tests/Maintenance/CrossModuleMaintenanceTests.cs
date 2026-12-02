using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Domain;
using RentCar.Modules.Fleet.Application.Vehicles;
using RentCar.Modules.Fleet.Application.Vehicles.EventHandlers;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Payments.Application;
using RentCar.Modules.Payments.Application.Invoicing;
using RentCar.Modules.Payments.Domain.Invoicing;
using RentCar.Shared.Results;
using RentCar.Tests.Booking;
using RentCar.Tests.Inspections;
using RentCar.Tests.Payments;

namespace RentCar.Tests.Maintenance;

/// <summary>The parts of the other modules Maintenance relies on: late damages, the booking reassigner, Fleet's service events.</summary>
public sealed class CrossModuleMaintenanceTests
{
    // ---- Damage found after the booking was closed (Inspections → Payments) ----

    private static async Task<(InspectionsHarness H, Inspection Return)> ClosedRentalAsync(bool fullInsurance = false)
    {
        var h = new InspectionsHarness(fullInsurance);
        h.CompletedPickup();
        var ret = h.DraftReturn();
        InspectionTestData.Ok(await h.Workflow.RecordReadingsAsync(ret.Id, new ReadingsRequest(10_300, 100, true, null)));
        InspectionTestData.Ok(await h.Workflow.CompleteAsync(ret.Id));
        h.Bookings.GetBookingAsync(InspectionTestData.BookingId, Arg.Any<CancellationToken>()).Returns(new BookingInfo(
            InspectionTestData.BookingId, InspectionTestData.PartnerId, InspectionTestData.CustomerId, InspectionTestData.VehicleId, "Completed",
            InspectionTestData.Now.AddDays(-3), InspectionTestData.Now, fullInsurance ? [new RentalExtraSelection(ExtraType.FullInsurance)] : [], 10_000, 100));
        return (h, ret);
    }

    [Fact]
    public async Task A_late_damage_gets_its_own_case_and_once_approved_is_invoiced_separately()
    {
        var (h, ret) = await ClosedRentalAsync();
        var hashBefore = ret.ContentHash;

        var damageCase = InspectionTestData.Ok(await h.Workflow.ReportLateDamageAsync(ret.Id,
            new AddDamageRequest(VehicleZone.Interior, VehicleComponent.DriverSeat, DamageType.Crack, 2, "Scaun rupt, găsit la curățenie", null)));
        InspectionTestData.Ok(await h.Cases.EstimateAsync(damageCase.Id, new EstimateRequest(700m, null)));
        InspectionTestData.Ok(await h.Cases.ApproveAsync(damageCase.Id, new ApproveRequest(null)));

        Assert.True(damageCase.IsLate);
        Assert.Equal(DamageCaseStatus.Charged, damageCase.Status); // invoiced, not waiting for a FinishRental
        var late = Assert.Single(damageCase.DomainEvents.OfType<LateDamageChargeApprovedIntegrationEvent>());
        Assert.Equal((InspectionTestData.BookingId, InspectionTestData.CustomerId, 700m), (late.BookingId, late.CustomerId, late.Amount));
        Assert.Single(damageCase.DomainEvents.OfType<DamageCaseApprovedIntegrationEvent>()); // → Maintenance: repair work order
        var damage = Assert.Single(ret.Damages, d => d.IsLate);
        Assert.True(damage.IsNew);
        Assert.Equal(hashBefore, ret.ComputeContentHash()); // the confirmed report is unchanged
    }

    [Fact]
    public async Task A_late_damage_covered_by_full_insurance_is_not_invoiced()
    {
        var (h, ret) = await ClosedRentalAsync(fullInsurance: true);

        var damageCase = InspectionTestData.Ok(await h.Workflow.ReportLateDamageAsync(ret.Id,
            new AddDamageRequest(VehicleZone.Rear, VehicleComponent.RearBumper, DamageType.Dent, 2, "Lovitură", null)));
        InspectionTestData.Ok(await h.Cases.EstimateAsync(damageCase.Id, new EstimateRequest(900m, null)));
        InspectionTestData.Ok(await h.Cases.ApproveAsync(damageCase.Id, new ApproveRequest(null)));

        Assert.Equal(DamageCaseStatus.Waived, damageCase.Status);
        Assert.Empty(damageCase.DomainEvents.OfType<LateDamageChargeApprovedIntegrationEvent>());
        Assert.Single(damageCase.DomainEvents.OfType<DamageCaseApprovedIntegrationEvent>()); // the car is still repaired
    }

    [Fact]
    public async Task A_late_damage_needs_a_closed_booking()
    {
        var (h, ret) = await ClosedRentalAsync();
        h.Bookings.GetBookingAsync(InspectionTestData.BookingId, Arg.Any<CancellationToken>()).Returns(new BookingInfo(
            InspectionTestData.BookingId, InspectionTestData.PartnerId, InspectionTestData.CustomerId, InspectionTestData.VehicleId, "Active",
            InspectionTestData.Now, InspectionTestData.Now.AddDays(1), [], 10_000, 100));

        var result = await h.Workflow.ReportLateDamageAsync(ret.Id, new AddDamageRequest(VehicleZone.Rear, VehicleComponent.RearBumper, DamageType.Dent, 2, "x", null));

        Assert.Equal("Inspections.BookingNotClosed", result.Error.Code);
    }

    [Fact]
    public async Task Payments_issues_one_late_damage_invoice_per_case_with_the_director()
    {
        var repository = new InMemoryPaymentsRepository();
        var partners = Substitute.For<IPartnerDirectory>();
        var customers = Substitute.For<ICustomerDirectory>();
        var partnerId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        partners.GetPartnerAsync(partnerId, Arg.Any<CancellationToken>()).Returns(new PartnerInfo(partnerId, "AutoRent SRL", "1003600000001", "office@autorent.md", "+373", true));
        customers.GetCustomerAsync(customerId, Arg.Any<CancellationToken>()).Returns(new CustomerInfo(customerId, "ion@example.md", "Ion Popescu", null, null, "B", CustomerVerificationStatus.Approved, false, null));
        var clock = TestClocks.Chisinau(new TestTimeProvider(new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero)));
        var issuer = new InvoiceIssuer(repository, new InvoiceNumberGenerator(repository), new InvoiceDirector(), partners, customers, clock,
            Options.Create(new PaymentsOptions()), NullLogger<InvoiceIssuer>.Instance);
        var bookingId = Guid.NewGuid();
        LateDamageChargeApprovedIntegrationEvent Event(Guid caseId) => new(caseId, bookingId, partnerId, customerId, "Scaun rupt", 700m, "MDL", DateTime.UtcNow);
        var first = Event(Guid.NewGuid());

        await issuer.IssueForLateDamageAsync(first, CancellationToken.None);
        await issuer.IssueForLateDamageAsync(first, CancellationToken.None);              // delivered again
        await issuer.IssueForLateDamageAsync(Event(Guid.NewGuid()), CancellationToken.None); // a second damage of the same booking

        var invoices = repository.Entities.OfType<Invoice>().ToList();
        Assert.Equal(2, invoices.Count);
        Assert.All(invoices, i => Assert.Equal((InvoiceType.LateDamage, bookingId, 700m), (i.Type, i.BookingId!.Value, i.TotalGross)));
        Assert.Equal(InvoiceDirector.LateDamageReference(first.DamageCaseId), invoices[0].SourceReference);
        Assert.Contains("după returnare", invoices[0].Lines.Single().Description);
    }

    // ---- Booking: reassignment of the bookings of a vehicle going to service ----

    [Fact]
    public async Task Booking_reassigner_moves_bookings_with_the_reassign_command_or_proposes_alternatives()
    {
        var h = new BookingTestHarness();
        var serviced = Guid.NewGuid();
        var spare = Guid.NewGuid();
        var movable = h.Store(h.BookingIn(BookingStatus.Confirmed, serviced, BookingTestHarness.Now.AddDays(2), days: 2));
        var stuck = h.Store(h.BookingIn(BookingStatus.Confirmed, serviced, BookingTestHarness.Now.AddDays(6), days: 2));
        var active = h.Store(h.BookingIn(BookingStatus.Active, serviced, BookingTestHarness.Now.AddDays(-1), days: 1));
        // Same class at the location: free only for the first booking; another class free for the second.
        h.Fleet.SearchVehiclesAsync(Arg.Is<FleetVehicleSearch>(s => s.Class == VehicleClass.Compact), Arg.Any<CancellationToken>()).Returns(c =>
            Task.FromResult<IReadOnlyList<FleetVehicleInfo>>(c.Arg<FleetVehicleSearch>().DocumentsValidFrom < DateOnly.FromDateTime(BookingTestHarness.Now.AddDays(5))
                ? [BookingTestHarness.Vehicle(serviced), BookingTestHarness.Vehicle(spare)]
                : [BookingTestHarness.Vehicle(serviced)]));
        h.Fleet.SearchVehiclesAsync(Arg.Is<FleetVehicleSearch>(s => s.Class == null), Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<IReadOnlyList<FleetVehicleInfo>>([BookingTestHarness.Vehicle(Guid.NewGuid(), VehicleClass.Economy)]));
        var reassigner = new VehicleBookingsReassigner(h.Repository, h.Availability, h.Fleet, h.Factory, h.Invoker, NullLogger<VehicleBookingsReassigner>.Instance);

        var results = await reassigner.ReassignAffectedBookingsAsync(serviced, BookingTestHarness.Now.AddDays(-2), BookingTestHarness.Now.AddDays(30), "Revizie");

        Assert.Equal(3, results.Count);
        var moved = results.Single(r => r.BookingId == movable.Id);
        Assert.Equal(spare, moved.NewVehicleId);
        Assert.Equal(spare, movable.VehicleId);
        Assert.Contains(h.Repository.Audit, a => a.BookingId == movable.Id && a.Action == "ReassignVehicle" && a.Succeeded); // the existing command, audited
        var notMoved = results.Single(r => r.BookingId == stuck.Id);
        Assert.False(notMoved.Moved);
        Assert.Contains("Economy", Assert.Single(notMoved.Alternatives));
        Assert.True(results.Single(r => r.BookingId == active.Id).IsActiveRental);
        Assert.Equal(serviced, active.VehicleId);
    }

    // ---- Fleet: in / out of service from Maintenance ----

    [Theory]
    [InlineData(VehicleStatus.Available, VehicleStatus.InService)]
    [InlineData(VehicleStatus.Damaged, VehicleStatus.InService)]
    [InlineData(VehicleStatus.Rented, VehicleStatus.Rented)] // cannot service a car the client has
    public async Task Fleet_sends_the_vehicle_to_service_and_back(VehicleStatus from, VehicleStatus expected)
    {
        var now = new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
        var today = DateOnly.FromDateTime(now);
        var vehicle = Vehicle.Register(Guid.NewGuid(), Guid.NewGuid(), "WVWZZZ1KZ8W000002", "SRV 001", "Skoda", "Octavia", 2023, 10_000,
            FuelType.Diesel, Transmission.Manual, 5, VehicleClass.Compact, "Alb", null, null, now);
        vehicle.AddDocument(VehicleDocumentType.Rca, "RCA-1", today.AddMonths(-1), today.AddYears(1), now);
        vehicle.AddDocument(VehicleDocumentType.Itp, "ITP-1", today.AddMonths(-1), today.AddYears(1), now);
        if (from == VehicleStatus.Damaged) Assert.True(vehicle.ReportDamage(now).IsSuccess);
        if (from == VehicleStatus.Rented) Assert.True(vehicle.Reserve(now, DateOnly.FromDateTime(now)).IsSuccess && vehicle.StartRental(now).IsSuccess);
        var vehicles = Substitute.For<IVehicleRepository>();
        vehicles.GetByIdAsync(vehicle.Id, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(vehicle);
        vehicles.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(Result.Success());
        var handler = new BookingEventsHandler(vehicles, TestClocks.Chisinau(new TestTimeProvider(new DateTimeOffset(now))), NullLogger<BookingEventsHandler>.Instance);

        await handler.HandleAsync(new VehicleServiceStartedIntegrationEvent(vehicle.Id, Guid.NewGuid(), "WO-1: Revizie", now));
        Assert.Equal(expected, vehicle.Status);

        await handler.HandleAsync(new VehicleServiceEndedIntegrationEvent(vehicle.Id, Guid.NewGuid(), "WO-1 închisă", now));
        Assert.Equal(from == VehicleStatus.Rented ? VehicleStatus.Rented : VehicleStatus.Available, vehicle.Status);
    }
}
