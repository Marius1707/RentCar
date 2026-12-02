using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Modules.Fleet.Domain.Vehicles.Events;
using RentCar.Modules.Fleet.Domain.Vehicles.States;
using RentCar.Shared.Results;

namespace RentCar.Tests.Fleet;

public sealed class VehicleStateTransitionTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>The full allowed-transition table (spec §2). Anything not listed must be rejected.</summary>
    private static readonly Dictionary<(VehicleStatus From, VehicleTransition Transition), VehicleStatus> Allowed = new()
    {
        [(VehicleStatus.Available, VehicleTransition.Reserve)] = VehicleStatus.Reserved,
        [(VehicleStatus.Available, VehicleTransition.SendToService)] = VehicleStatus.InService,
        [(VehicleStatus.Available, VehicleTransition.ReportDamage)] = VehicleStatus.Damaged,
        [(VehicleStatus.Available, VehicleTransition.Decommission)] = VehicleStatus.Decommissioned,

        [(VehicleStatus.Reserved, VehicleTransition.StartRental)] = VehicleStatus.Rented,
        [(VehicleStatus.Reserved, VehicleTransition.CancelReservation)] = VehicleStatus.Available,
        [(VehicleStatus.Reserved, VehicleTransition.SendToService)] = VehicleStatus.InService,
        [(VehicleStatus.Reserved, VehicleTransition.ReportDamage)] = VehicleStatus.Damaged,

        [(VehicleStatus.Rented, VehicleTransition.Return)] = VehicleStatus.UnderInspection,

        [(VehicleStatus.UnderInspection, VehicleTransition.CompleteInspection)] = VehicleStatus.Available,
        [(VehicleStatus.UnderInspection, VehicleTransition.ReportDamage)] = VehicleStatus.Damaged,
        [(VehicleStatus.UnderInspection, VehicleTransition.SendToService)] = VehicleStatus.InService,

        [(VehicleStatus.InService, VehicleTransition.CompleteService)] = VehicleStatus.Available,
        [(VehicleStatus.InService, VehicleTransition.Decommission)] = VehicleStatus.Decommissioned,

        [(VehicleStatus.Damaged, VehicleTransition.SendToService)] = VehicleStatus.InService,
        [(VehicleStatus.Damaged, VehicleTransition.Decommission)] = VehicleStatus.Decommissioned,
    };

    /// <summary>Shortest valid path from Available to each status.</summary>
    private static readonly Dictionary<VehicleStatus, VehicleTransition[]> PathTo = new()
    {
        [VehicleStatus.Available] = [],
        [VehicleStatus.Reserved] = [VehicleTransition.Reserve],
        [VehicleStatus.Rented] = [VehicleTransition.Reserve, VehicleTransition.StartRental],
        [VehicleStatus.UnderInspection] = [VehicleTransition.Reserve, VehicleTransition.StartRental, VehicleTransition.Return],
        [VehicleStatus.InService] = [VehicleTransition.SendToService],
        [VehicleStatus.Damaged] = [VehicleTransition.ReportDamage],
        [VehicleStatus.Decommissioned] = [VehicleTransition.Decommission],
    };

    public static TheoryData<VehicleStatus, VehicleTransition, VehicleStatus> ValidTransitions()
    {
        var data = new TheoryData<VehicleStatus, VehicleTransition, VehicleStatus>();
        foreach (var ((from, transition), to) in Allowed)
        {
            data.Add(from, transition, to);
        }

        return data;
    }

    public static TheoryData<VehicleStatus, VehicleTransition> InvalidTransitions()
    {
        var data = new TheoryData<VehicleStatus, VehicleTransition>();
        foreach (var from in Enum.GetValues<VehicleStatus>())
        {
            foreach (var transition in Enum.GetValues<VehicleTransition>())
            {
                if (!Allowed.ContainsKey((from, transition)))
                {
                    data.Add(from, transition);
                }
            }
        }

        return data;
    }

    [Fact]
    public void New_vehicle_is_available()
    {
        var vehicle = CreateVehicle();

        Assert.Equal(VehicleStatus.Available, vehicle.Status);
        Assert.IsType<AvailableState>(vehicle.State);
    }

    [Theory]
    [MemberData(nameof(ValidTransitions))]
    public void Valid_transition_changes_status_and_raises_event(
        VehicleStatus from, VehicleTransition transition, VehicleStatus expected)
    {
        var vehicle = CreateVehicleIn(from);

        var result = vehicle.Apply(transition, Now, "test");

        Assert.True(result.IsSuccess, result.Error.Message);
        Assert.Equal(expected, vehicle.Status);
        Assert.Equal(expected, vehicle.State.Status);

        var raised = Assert.Single(vehicle.DomainEvents.OfType<VehicleStatusChangedDomainEvent>());
        Assert.Equal(vehicle.Id, raised.VehicleId);
        Assert.Equal(from, raised.From);
        Assert.Equal(expected, raised.To);
        Assert.Equal(transition, raised.Transition);
        Assert.Equal("test", raised.Reason);
        Assert.Equal(Now, raised.OccurredOnUtc);
    }

    [Theory]
    [MemberData(nameof(InvalidTransitions))]
    public void Invalid_transition_returns_error_and_keeps_state(VehicleStatus from, VehicleTransition transition)
    {
        var vehicle = CreateVehicleIn(from);

        var result = vehicle.Apply(transition, Now);

        Assert.True(result.IsFailure);
        Assert.Equal("Fleet.Vehicle.InvalidTransition", result.Error.Code);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        Assert.Equal(from, vehicle.Status);
        Assert.Empty(vehicle.DomainEvents);
    }

    [Fact]
    public void Main_rental_cycle_returns_vehicle_to_available()
    {
        var vehicle = CreateVehicle();

        Assert.True(vehicle.Reserve(Now, DateOnly.FromDateTime(Now)).IsSuccess);
        Assert.True(vehicle.StartRental(Now).IsSuccess);
        Assert.True(vehicle.Return(Now).IsSuccess);
        Assert.True(vehicle.CompleteInspection(Now).IsSuccess);

        Assert.Equal(VehicleStatus.Available, vehicle.Status);
        Assert.Equal(
            [VehicleStatus.Reserved, VehicleStatus.Rented, VehicleStatus.UnderInspection, VehicleStatus.Available],
            vehicle.DomainEvents.OfType<VehicleStatusChangedDomainEvent>().Select(e => e.To));
    }

    [Fact]
    public void Decommissioned_is_terminal()
    {
        var vehicle = CreateVehicleIn(VehicleStatus.Decommissioned);

        foreach (var transition in Enum.GetValues<VehicleTransition>())
        {
            Assert.True(vehicle.Apply(transition, Now).IsFailure, $"{transition} should be rejected.");
        }

        Assert.Equal(VehicleStatus.Decommissioned, vehicle.Status);
    }

    // ---- Mandatory documents (RCA + ITP) ----

    private static DateOnly Today => DateOnly.FromDateTime(Now);

    [Fact]
    public void Vehicle_without_any_document_cannot_be_reserved()
    {
        var vehicle = CreateVehicle(withMandatoryDocuments: false);

        AssertReservationBlocked(vehicle, VehicleDocumentType.Rca);
    }

    [Theory]
    [InlineData(VehicleDocumentType.Rca, VehicleDocumentType.Itp)]
    [InlineData(VehicleDocumentType.Itp, VehicleDocumentType.Rca)]
    public void Missing_mandatory_document_blocks_reservation(VehicleDocumentType present, VehicleDocumentType missing)
    {
        var vehicle = CreateVehicle(withMandatoryDocuments: false);
        vehicle.AddDocument(present, "DOC-1", Today.AddMonths(-1), Today.AddYears(1), Now);

        AssertReservationBlocked(vehicle, missing);
    }

    [Theory]
    [InlineData(VehicleDocumentType.Rca)]
    [InlineData(VehicleDocumentType.Itp)]
    public void Expired_mandatory_document_blocks_reservation(VehicleDocumentType expired)
    {
        var vehicle = CreateVehicle(withMandatoryDocuments: false);
        AddValid(vehicle, Other(expired));
        vehicle.AddDocument(expired, "OLD", Today.AddYears(-1), Today.AddDays(-1), Now);

        AssertReservationBlocked(vehicle, expired);
    }

    [Theory]
    [InlineData(VehicleDocumentType.Rca)]
    [InlineData(VehicleDocumentType.Itp)]
    public void Mandatory_document_not_yet_in_force_blocks_reservation(VehicleDocumentType future)
    {
        var vehicle = CreateVehicle(withMandatoryDocuments: false);
        AddValid(vehicle, Other(future));
        vehicle.AddDocument(future, "NEXT", Today.AddDays(1), Today.AddYears(1), Now);

        AssertReservationBlocked(vehicle, future);
    }

    [Fact]
    public void Documents_valid_on_their_last_day_allow_reservation()
    {
        var vehicle = CreateVehicle(withMandatoryDocuments: false);
        vehicle.AddDocument(VehicleDocumentType.Rca, "RCA", Today.AddYears(-1), Today, Now);
        vehicle.AddDocument(VehicleDocumentType.Itp, "ITP", Today, Today.AddYears(1), Now);

        Assert.True(vehicle.Reserve(Now, DateOnly.FromDateTime(Now)).IsSuccess);
    }

    [Fact]
    public void Can_reserve_when_expired_document_was_renewed()
    {
        var vehicle = CreateVehicle(withMandatoryDocuments: false);
        AddValid(vehicle, VehicleDocumentType.Itp);
        vehicle.AddDocument(VehicleDocumentType.Rca, "OLD", Today.AddYears(-1), Today.AddDays(-1), Now);
        AssertReservationBlocked(vehicle, VehicleDocumentType.Rca);

        vehicle.AddDocument(VehicleDocumentType.Rca, "NEW", Today, Today.AddYears(1), Now);

        Assert.True(vehicle.Reserve(Now, DateOnly.FromDateTime(Now)).IsSuccess);
        Assert.Equal(VehicleStatus.Reserved, vehicle.Status);
    }

    [Fact]
    public void Casco_and_vignette_are_not_required()
    {
        var vehicle = CreateVehicle(); // valid RCA + ITP only
        vehicle.AddDocument(VehicleDocumentType.Casco, "CASCO-1", Today.AddYears(-1), Today.AddDays(-1), Now);

        Assert.True(vehicle.Reserve(Now, DateOnly.FromDateTime(Now)).IsSuccess);
    }

    [Fact]
    public void Missing_documents_do_not_block_other_transitions()
    {
        var vehicle = CreateVehicle(withMandatoryDocuments: false);

        Assert.True(vehicle.SendToService(Now).IsSuccess);
        Assert.True(vehicle.CompleteService(Now).IsSuccess);
    }

    private static void AssertReservationBlocked(Vehicle vehicle, VehicleDocumentType expectedMissing)
    {
        vehicle.ClearDomainEvents();

        var result = vehicle.Reserve(Now, DateOnly.FromDateTime(Now));

        Assert.True(result.IsFailure);
        Assert.Equal("Fleet.Vehicle.MandatoryDocumentMissing", result.Error.Code);
        Assert.Contains(expectedMissing.ToString().ToUpperInvariant(), result.Error.Message);
        Assert.Equal(VehicleStatus.Available, vehicle.Status);
        Assert.Empty(vehicle.DomainEvents);
    }

    private static VehicleDocumentType Other(VehicleDocumentType type) =>
        type == VehicleDocumentType.Rca ? VehicleDocumentType.Itp : VehicleDocumentType.Rca;

    private static void AddValid(Vehicle vehicle, VehicleDocumentType type) =>
        vehicle.AddDocument(type, $"{type}-VALID", Today.AddMonths(-1), Today.AddYears(1), Now);

    [Theory]
    [InlineData(VehicleStatus.Available, true)]
    [InlineData(VehicleStatus.Decommissioned, true)]
    [InlineData(VehicleStatus.Reserved, false)]
    [InlineData(VehicleStatus.Rented, false)]
    [InlineData(VehicleStatus.UnderInspection, false)]
    [InlineData(VehicleStatus.InService, false)]
    [InlineData(VehicleStatus.Damaged, false)]
    public void Only_available_or_decommissioned_vehicles_can_be_deleted(VehicleStatus status, bool expected)
    {
        Assert.Equal(expected, CreateVehicleIn(status).State.CanBeDeleted);
    }

    private static Vehicle CreateVehicleIn(VehicleStatus status)
    {
        var vehicle = CreateVehicle();
        foreach (var step in PathTo[status])
        {
            var result = vehicle.Apply(step, Now);
            Assert.True(result.IsSuccess, $"Setup step {step} failed: {result.Error.Message}");
        }

        Assert.Equal(status, vehicle.Status);
        vehicle.ClearDomainEvents();
        return vehicle;
    }

    /// <param name="withMandatoryDocuments">Adds a valid RCA and ITP, so the vehicle can be reserved.</param>
    private static Vehicle CreateVehicle(bool withMandatoryDocuments = true)
    {
        var vehicle = Vehicle.Register(
            partnerId: Guid.NewGuid(),
            currentLocationId: Guid.NewGuid(),
            vin: "WVWZZZ1KZBW000001",
            registrationNumber: "abc 123",
            make: "Volkswagen",
            model: "Golf",
            year: 2023,
            mileage: 12_000,
            fuelType: FuelType.Petrol,
            transmission: Transmission.Automatic,
            seats: 5,
            vehicleClass: VehicleClass.Compact,
            color: "White",
            photos: null,
            features: ["AirConditioning"],
            utcNow: Now);

        if (withMandatoryDocuments)
        {
            AddValid(vehicle, VehicleDocumentType.Rca);
            AddValid(vehicle, VehicleDocumentType.Itp);
        }

        vehicle.ClearDomainEvents();
        return vehicle;
    }
}
