using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Inspections.Domain.Creation;
using RentCar.Shared.Files;
using RentCar.Shared.Results;

namespace RentCar.Tests.Inspections;

internal static class InspectionTestData
{
    public static readonly DateTime Now = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
    public static readonly Guid PartnerId = Guid.Parse("0193a1b2-0000-7000-8000-0000000001aa");
    public static readonly Guid VehicleId = Guid.Parse("0193a1b2-0000-7000-8000-0000000001bb");
    public static readonly Guid BookingId = Guid.Parse("0193a1b2-0000-7000-8000-0000000001cc");
    public static readonly Guid CustomerId = Guid.Parse("0193a1b2-0000-7000-8000-0000000001dd");

    public static InspectionRequest Request(FuelType fuel = FuelType.Diesel, PickupReference? pickup = null, params ExtraType[] extras) =>
        new(PartnerId, VehicleId, fuel, BookingId, CustomerId, InspectorId: null, extras, pickup);

    public static Inspection Pickup(params ExtraType[] extras) => new PickupInspectionCreator().CreateInspection(Request(extras: extras), Now);

    public static Inspection Return(PickupReference? pickup = null) =>
        new ReturnInspectionCreator().CreateInspection(Request(pickup: pickup ?? new PickupReference(null, 10_000, 100)), Now);

    public static Damage Add(Inspection inspection, VehicleZone zone, VehicleComponent component, DamageType type, int severity, string description = "test") =>
        Ok(inspection.AddDamage(zone, component, type, severity, description, [], Now));

    /// <summary>Readings + complete with no new damage (pickup) — a reference for a return.</summary>
    public static Inspection Completed(Inspection inspection, int mileage = 10_000, int fuel = 100, IReadOnlySet<Guid>? newIds = null)
    {
        Ok(inspection.RecordReadings(mileage, fuel, isClean: true, notes: null));
        Ok(inspection.Complete(newIds ?? new HashSet<Guid>(), severeSeverity: 4, completedBy: null, Now));
        return inspection;
    }

    public static T Ok<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null);
        return result.Value;
    }

    public static void Ok(Result result) => Assert.True(result.IsSuccess, result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null);
}

internal sealed class InMemoryInspectionsRepository : IInspectionsRepository
{
    public List<Inspection> Inspections { get; } = [];

    public List<DamageCase> Cases { get; } = [];

    public List<DamageRateCard> RateCards { get; } = [];

    public int Saves { get; private set; }

    public Task<Inspection?> GetAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Inspections.FirstOrDefault(i => i.Id == id));

    public Task<Inspection?> GetForBookingAsync(Guid bookingId, InspectionKind kind, CancellationToken ct = default) =>
        Task.FromResult(Inspections.FirstOrDefault(i => i.BookingId == bookingId && i.Kind == kind));

    public Task<IReadOnlyList<Inspection>> ListAsync(InspectionFilter filter, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Inspection>>(Inspections.Where(i => filter.PartnerId is null || i.PartnerId == filter.PartnerId).ToList());

    public void Add(Inspection inspection) => Inspections.Add(inspection);

    public Task<DamageCase?> GetCaseAsync(Guid caseId, CancellationToken ct = default) => Task.FromResult(Cases.FirstOrDefault(c => c.Id == caseId));

    public Task<IReadOnlyList<DamageCase>> ListCasesAsync(DamageCaseFilter filter, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DamageCase>>(Cases.Where(c => filter.PartnerId is null || c.PartnerId == filter.PartnerId).ToList());

    public Task<IReadOnlyList<DamageCase>> ListCasesForInspectionAsync(Guid inspectionId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DamageCase>>(Cases.Where(c => c.InspectionId == inspectionId).ToList());

    public void Add(DamageCase damageCase) => Cases.Add(damageCase);

    public Task<DamageRateCard?> GetRateCardAsync(Guid partnerId, CancellationToken ct = default) => Task.FromResult(RateCards.FirstOrDefault(r => r.PartnerId == partnerId));

    public void Add(DamageRateCard rateCard) => RateCards.Add(rateCard);

    public Task<Result> SaveChangesAsync(CancellationToken ct = default)
    {
        Saves++;
        return Task.FromResult(Result.Success());
    }
}

/// <summary>Inspections application services with the in-memory repository and substitutes for Booking, Fleet, Identity and Contracts.</summary>
internal sealed class InspectionsHarness
{
    public InspectionsHarness(bool fullInsurance = false, FuelType fuel = FuelType.Diesel)
    {
        Time = new TestTimeProvider(InspectionTestData.Now);
        Clock = TestClocks.Chisinau(Time);
        CurrentUser = TestCurrentUser.Mechanic(InspectionTestData.PartnerId);
        Bookings.GetBookingAsync(InspectionTestData.BookingId, Arg.Any<CancellationToken>()).Returns(new BookingInfo(
            InspectionTestData.BookingId, InspectionTestData.PartnerId, InspectionTestData.CustomerId, InspectionTestData.VehicleId, "Active",
            InspectionTestData.Now.AddDays(-3), InspectionTestData.Now,
            fullInsurance ? [new RentalExtraSelection(ExtraType.FullInsurance), new RentalExtraSelection(ExtraType.ChildSeat)] : [new RentalExtraSelection(ExtraType.ChildSeat)],
            PickupMileage: 10_000, PickupFuelLevel: 100));
        Fleet.GetVehicleAsync(InspectionTestData.VehicleId, Arg.Any<CancellationToken>()).Returns(new FleetVehicleInfo(
            InspectionTestData.VehicleId, InspectionTestData.PartnerId, Guid.NewGuid(), "ABC 123", "Skoda", "Octavia", VehicleClass.Compact, 5, false, fuel));
        Customers.GetCustomerAsync(InspectionTestData.CustomerId, Arg.Any<CancellationToken>()).Returns(new CustomerInfo(
            InspectionTestData.CustomerId, "ion@example.md", "Ion Popescu", null, null, "B", CustomerVerificationStatus.Approved, false, null, Phone: "+37369000000"));
        Files.SaveAsync(default!, default!, default!, default).ReturnsForAnyArgs(c =>
            new StoredFile($"{c.ArgAt<string>(0)}/{Guid.NewGuid():N}-{c.ArgAt<string>(1)}", c.ArgAt<string>(2), c.ArgAt<ReadOnlyMemory<byte>>(3).Length, "ab"));

        var options = Options.Create(new InspectionsOptions());
        Workflow = new InspectionWorkflow(Repository,
            new InspectionCreatorProvider([new PickupInspectionCreator(), new ReturnInspectionCreator(), new MaintenanceInspectionCreator()]),
            new DamageRateCardProvider(Repository), Bookings, Fleet, Files, CurrentUser, Clock, options, NullLogger<InspectionWorkflow>.Instance);
        Service = new InspectionService(Repository, Workflow, NullLogger<InspectionService>.Instance);
        Cases = new DamageCaseService(Repository, CurrentUser, Clock);
        Confirmations = new InspectionConfirmationService(Repository, Signing, Customers, CurrentUser);
    }

    public InMemoryInspectionsRepository Repository { get; } = new();
    public IBookingDirectory Bookings { get; } = Substitute.For<IBookingDirectory>();
    public IFleetDirectory Fleet { get; } = Substitute.For<IFleetDirectory>();
    public ICustomerDirectory Customers { get; } = Substitute.For<ICustomerDirectory>();
    public IFileStorage Files { get; } = Substitute.For<IFileStorage>();
    public IDocumentSigningService Signing { get; } = Substitute.For<IDocumentSigningService>();
    public TestTimeProvider Time { get; }
    public Shared.Time.IClock Clock { get; }
    public TestCurrentUser CurrentUser { get; }
    public InspectionWorkflow Workflow { get; }
    public InspectionService Service { get; }
    public DamageCaseService Cases { get; }
    public InspectionConfirmationService Confirmations { get; }

    /// <summary>A completed pickup inspection of the booking (optionally with pre-existing damages).</summary>
    public Inspection CompletedPickup(Action<Inspection>? damages = null)
    {
        var pickup = InspectionTestData.Ok(Workflow.CreateAsync(new CreateInspectionRequest(InspectionKind.Pickup, InspectionTestData.BookingId, null)).Result);
        damages?.Invoke(pickup);
        InspectionTestData.Ok(pickup.RecordReadings(10_000, 100, true, null));
        InspectionTestData.Ok(Workflow.CompleteAsync(pickup.Id).Result);
        return pickup;
    }

    public Inspection DraftReturn() =>
        InspectionTestData.Ok(Workflow.CreateAsync(new CreateInspectionRequest(InspectionKind.Return, InspectionTestData.BookingId, null)).Result);
}
