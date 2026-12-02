using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Domain.Vehicles.States;

/// <summary>Available → Reserved | InService | Damaged | Decommissioned.</summary>
public sealed class AvailableState : VehicleState
{
    public override VehicleStatus Status => VehicleStatus.Available;

    public override bool CanBeDeleted => true;

    public override Result<VehicleState> Reserve(Vehicle vehicle, DateOnly today)
    {
        // Spec §2: RCA and ITP are mandatory — without a valid one (missing, expired or not yet
        // in force) the vehicle cannot be reserved.
        var missing = vehicle.FirstMissingMandatoryDocument(today);
        if (missing is not null)
        {
            return VehicleErrors.MandatoryDocumentMissing(missing.Value);
        }

        return new ReservedState();
    }

    public override Result<VehicleState> SendToService(Vehicle vehicle) => new InServiceState();

    public override Result<VehicleState> ReportDamage(Vehicle vehicle) => new DamagedState();

    public override Result<VehicleState> Decommission(Vehicle vehicle) => new DecommissionedState();
}
