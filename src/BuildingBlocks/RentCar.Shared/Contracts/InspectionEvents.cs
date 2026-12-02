using RentCar.Shared.Events;

namespace RentCar.Shared.Contracts;

public enum InspectionKind
{
    Pickup,
    Return,
    Maintenance
}

/// <summary>
/// An inspection was completed (Inspections' outbox). Fleet: mileage updated; a return inspection of a rented
/// vehicle moves it to UnderInspection until the booking is closed.
/// </summary>
public sealed record VehicleInspectedIntegrationEvent(
    Guid InspectionId,
    InspectionKind Kind,
    Guid VehicleId,
    Guid? BookingId,
    int Mileage,
    int FuelLevelPercent,
    int NewDamageCount,
    bool HasSevereDamage,
    DateTime OccurredOnUtc) : IIntegrationEvent;
