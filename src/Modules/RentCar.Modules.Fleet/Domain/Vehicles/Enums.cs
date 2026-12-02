namespace RentCar.Modules.Fleet.Domain.Vehicles;

// FuelType, Transmission and VehicleClass are shared vocabulary: RentCar.Shared.Contracts.

/// <summary>Persisted vehicle status. Behaviour for each value lives in a <see cref="States.VehicleState"/> class.</summary>
public enum VehicleStatus
{
    Available,
    Reserved,
    Rented,
    UnderInspection,
    InService,
    Damaged,
    Decommissioned
}

/// <summary>The actions that move a vehicle between states.</summary>
public enum VehicleTransition
{
    Reserve,
    CancelReservation,
    StartRental,
    Return,
    CompleteInspection,
    SendToService,
    CompleteService,
    ReportDamage,
    Decommission
}

public enum VehicleDocumentType
{
    Rca,
    Casco,
    Itp,
    Vignette
}
