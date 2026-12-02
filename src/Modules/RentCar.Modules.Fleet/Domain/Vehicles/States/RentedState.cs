using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Domain.Vehicles.States;

/// <summary>Rented → UnderInspection. Damage found during the rental is recorded at the return inspection.</summary>
public sealed class RentedState : VehicleState
{
    public override VehicleStatus Status => VehicleStatus.Rented;

    public override Result<VehicleState> Return(Vehicle vehicle) => new UnderInspectionState();
}
