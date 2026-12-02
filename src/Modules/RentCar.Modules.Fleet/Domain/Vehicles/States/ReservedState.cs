using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Domain.Vehicles.States;

/// <summary>Reserved → Rented | Available (cancelled) | InService | Damaged.</summary>
public sealed class ReservedState : VehicleState
{
    public override VehicleStatus Status => VehicleStatus.Reserved;

    public override Result<VehicleState> StartRental(Vehicle vehicle) => new RentedState();

    public override Result<VehicleState> CancelReservation(Vehicle vehicle) => new AvailableState();

    // Booking will reassign the reservation to another vehicle (spec §8).
    public override Result<VehicleState> SendToService(Vehicle vehicle) => new InServiceState();

    public override Result<VehicleState> ReportDamage(Vehicle vehicle) => new DamagedState();
}
