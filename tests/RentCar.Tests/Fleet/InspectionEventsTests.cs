using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RentCar.Modules.Fleet.Application.Vehicles;
using RentCar.Modules.Fleet.Application.Vehicles.EventHandlers;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Shared.Results;

namespace RentCar.Tests.Fleet;

/// <summary>Fleet follows the inspections: mileage, UnderInspection at the return inspection, then Available or Damaged at closing.</summary>
public sealed class InspectionEventsTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
    private readonly IVehicleRepository _vehicles = Substitute.For<IVehicleRepository>();
    private readonly BookingEventsHandler _handler;
    private readonly Vehicle _vehicle;

    public InspectionEventsTests()
    {
        _vehicle = Vehicle.Register(Guid.NewGuid(), Guid.NewGuid(), "WVWZZZ1KZ8W000001", "ABC 123", "Skoda", "Octavia", 2023, 10_000,
            FuelType.Diesel, Transmission.Manual, 5, VehicleClass.Compact, "Alb", null, null, Now);
        var today = DateOnly.FromDateTime(Now);
        _vehicle.AddDocument(VehicleDocumentType.Rca, "RCA-1", today.AddMonths(-1), today.AddYears(1), Now); // needed to reserve
        _vehicle.AddDocument(VehicleDocumentType.Itp, "ITP-1", today.AddMonths(-1), today.AddYears(1), Now);
        Assert.True(_vehicle.Reserve(Now, DateOnly.FromDateTime(Now)).IsSuccess);
        Assert.True(_vehicle.StartRental(Now).IsSuccess);
        _vehicles.GetByIdAsync(_vehicle.Id, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_vehicle);
        _vehicles.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(Result.Success());
        _handler = new BookingEventsHandler(_vehicles, TestClocks.Chisinau(new TestTimeProvider(new DateTimeOffset(Now))), NullLogger<BookingEventsHandler>.Instance);
    }

    private VehicleInspectedIntegrationEvent Inspected(InspectionKind kind, int mileage, bool severe = false) =>
        new(Guid.NewGuid(), kind, _vehicle.Id, Guid.NewGuid(), mileage, 80, severe ? 1 : 0, severe, Now);

    [Fact]
    public async Task Return_inspection_updates_the_mileage_and_puts_the_rented_car_under_inspection()
    {
        await _handler.HandleAsync(Inspected(InspectionKind.Return, 10_450));

        Assert.Equal(VehicleStatus.UnderInspection, _vehicle.Status);
        Assert.Equal(10_450, _vehicle.Mileage);
    }

    [Theory]
    [InlineData(true, VehicleStatus.Available)]
    [InlineData(false, VehicleStatus.Damaged)]
    public async Task Closing_the_booking_after_the_inspection_ends_it_available_or_damaged(bool passed, VehicleStatus expected)
    {
        await _handler.HandleAsync(Inspected(InspectionKind.Return, 10_450, severe: !passed));

        await _handler.HandleAsync(new BookingRentalCompletedIntegrationEvent(Guid.NewGuid(), _vehicle.Id, 10_450, passed, Now));

        Assert.Equal(expected, _vehicle.Status);
    }

    [Fact]
    public async Task Pickup_inspection_only_updates_the_mileage_and_never_lowers_it()
    {
        await _handler.HandleAsync(Inspected(InspectionKind.Pickup, 10_020));
        await _handler.HandleAsync(Inspected(InspectionKind.Pickup, 9_000));

        Assert.Equal(VehicleStatus.Rented, _vehicle.Status);
        Assert.Equal(10_020, _vehicle.Mileage);
    }
}

/// <summary>RCA / ITP validity is a calendar rule in the platform's time zone, not in UTC.</summary>
public sealed class ReservationLocalDateTests
{
    [Fact]
    public async Task Just_after_midnight_in_Chisinau_a_document_valid_from_today_allows_the_reservation()
    {
        var utcNow = new DateTime(2026, 11, 29, 22, 30, 0, DateTimeKind.Utc); // 30.11 00:30 in Chisinau, still 29.11 in UTC
        var localToday = new DateOnly(2026, 11, 30);
        var vehicle = Vehicle.Register(Guid.NewGuid(), Guid.NewGuid(), "WVWZZZ1KZ8W000002", "ABC 124", "Skoda", "Octavia", 2023, 10_000,
            FuelType.Diesel, Transmission.Manual, 5, VehicleClass.Compact, "Alb", null, null, utcNow);
        vehicle.AddDocument(VehicleDocumentType.Rca, "RCA-2", localToday, localToday.AddYears(1), utcNow);
        vehicle.AddDocument(VehicleDocumentType.Itp, "ITP-2", localToday, localToday.AddYears(1), utcNow);
        var vehicles = Substitute.For<IVehicleRepository>();
        vehicles.GetByIdAsync(vehicle.Id, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(vehicle);
        vehicles.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(Result.Success());
        var handler = new BookingEventsHandler(vehicles, TestClocks.Chisinau(new TestTimeProvider(new DateTimeOffset(utcNow))), NullLogger<BookingEventsHandler>.Instance);

        await handler.HandleAsync(new BookingVehicleReservedIntegrationEvent(Guid.NewGuid(), vehicle.Id, utcNow.AddHours(1), utcNow.AddDays(2), utcNow));

        Assert.Equal(VehicleStatus.Reserved, vehicle.Status);
    }
}

public sealed class FleetEventRetryTests
{
    [Fact]
    public async Task A_concurrent_change_of_the_car_makes_the_outbox_deliver_the_event_again()
    {
        var now = new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
        var vehicle = Vehicle.Register(Guid.NewGuid(), Guid.NewGuid(), "WVWZZZ1KZ8W000003", "ABC 125", "Skoda", "Octavia", 2023, 10_000,
            FuelType.Diesel, Transmission.Manual, 5, VehicleClass.Compact, "Alb", null, null, now);
        var vehicles = Substitute.For<IVehicleRepository>();
        vehicles.GetByIdAsync(vehicle.Id, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(vehicle);
        vehicles.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(Result.Failure(Error.Conflict("Vehicle.Concurrency", "modified by someone else")));
        var handler = new BookingEventsHandler(vehicles, TestClocks.Chisinau(new TestTimeProvider(new DateTimeOffset(now))), NullLogger<BookingEventsHandler>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(new VehicleInspectedIntegrationEvent(Guid.NewGuid(), InspectionKind.Pickup, vehicle.Id, Guid.NewGuid(), 10_200, 90, 0, false, now)));
    }
}
