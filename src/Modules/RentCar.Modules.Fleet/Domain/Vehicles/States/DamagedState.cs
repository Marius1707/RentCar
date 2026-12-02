using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Domain.Vehicles.States;

/// <summary>Damaged → InService (repair) | Decommissioned (total loss).</summary>
public sealed class DamagedState : VehicleState
{
    public override VehicleStatus Status => VehicleStatus.Damaged;

    public override Result<VehicleState> SendToService(Vehicle vehicle) => new InServiceState();

    public override Result<VehicleState> Decommission(Vehicle vehicle) => new DecommissionedState();
}
