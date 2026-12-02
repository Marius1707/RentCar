namespace RentCar.Modules.Fleet.Domain.Vehicles.States;

/// <summary>Terminal state: no transition is allowed.</summary>
public sealed class DecommissionedState : VehicleState
{
    public override VehicleStatus Status => VehicleStatus.Decommissioned;

    public override bool CanBeDeleted => true;
}
