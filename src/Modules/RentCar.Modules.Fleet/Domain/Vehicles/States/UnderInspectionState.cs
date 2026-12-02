using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Domain.Vehicles.States;

/// <summary>UnderInspection → Available | Damaged | InService.</summary>
public sealed class UnderInspectionState : VehicleState
{
    public override VehicleStatus Status => VehicleStatus.UnderInspection;

    public override Result<VehicleState> CompleteInspection(Vehicle vehicle) => new AvailableState();

    public override Result<VehicleState> ReportDamage(Vehicle vehicle) => new DamagedState();

    public override Result<VehicleState> SendToService(Vehicle vehicle) => new InServiceState();
}
