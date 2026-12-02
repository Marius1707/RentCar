using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Domain.Vehicles.States;

/// <summary>InService → Available | Decommissioned.</summary>
public sealed class InServiceState : VehicleState
{
    public override VehicleStatus Status => VehicleStatus.InService;

    public override Result<VehicleState> CompleteService(Vehicle vehicle) => new AvailableState();

    public override Result<VehicleState> Decommission(Vehicle vehicle) => new DecommissionedState();
}
