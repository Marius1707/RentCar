using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Domain.Vehicles.States;

/// <summary>
/// STATE pattern (spec §12, #10). Each vehicle status is a separate class that decides which
/// transitions are allowed from it and what the next state is. By default every transition is
/// rejected; a concrete state overrides only the transitions it allows.
/// The <see cref="Vehicle"/> (context) delegates to its current state and never contains
/// status-based if/switch logic itself.
/// </summary>
public abstract class VehicleState
{
    public abstract VehicleStatus Status { get; }

    /// <summary>Whether the vehicle may be hard-deleted while in this state.</summary>
    public virtual bool CanBeDeleted => false;

    public virtual Result<VehicleState> Reserve(Vehicle vehicle, DateOnly today) => NotAllowed(VehicleTransition.Reserve);

    public virtual Result<VehicleState> CancelReservation(Vehicle vehicle) => NotAllowed(VehicleTransition.CancelReservation);

    public virtual Result<VehicleState> StartRental(Vehicle vehicle) => NotAllowed(VehicleTransition.StartRental);

    public virtual Result<VehicleState> Return(Vehicle vehicle) => NotAllowed(VehicleTransition.Return);

    public virtual Result<VehicleState> CompleteInspection(Vehicle vehicle) => NotAllowed(VehicleTransition.CompleteInspection);

    public virtual Result<VehicleState> SendToService(Vehicle vehicle) => NotAllowed(VehicleTransition.SendToService);

    public virtual Result<VehicleState> CompleteService(Vehicle vehicle) => NotAllowed(VehicleTransition.CompleteService);

    public virtual Result<VehicleState> ReportDamage(Vehicle vehicle) => NotAllowed(VehicleTransition.ReportDamage);

    public virtual Result<VehicleState> Decommission(Vehicle vehicle) => NotAllowed(VehicleTransition.Decommission);

    /// <summary>Rehydrates the state object from the persisted status.</summary>
    public static VehicleState From(VehicleStatus status) => status switch
    {
        VehicleStatus.Available => new AvailableState(),
        VehicleStatus.Reserved => new ReservedState(),
        VehicleStatus.Rented => new RentedState(),
        VehicleStatus.UnderInspection => new UnderInspectionState(),
        VehicleStatus.InService => new InServiceState(),
        VehicleStatus.Damaged => new DamagedState(),
        VehicleStatus.Decommissioned => new DecommissionedState(),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown vehicle status.")
    };

    protected Result<VehicleState> NotAllowed(VehicleTransition transition) =>
        VehicleErrors.InvalidTransition(Status, transition);
}
