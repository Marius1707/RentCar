using RentCar.Shared.Events;

namespace RentCar.Modules.Fleet.Domain.Vehicles.Events;

/// <summary>Raised on every successful state transition of a vehicle.</summary>
public sealed record VehicleStatusChangedDomainEvent(
    Guid VehicleId,
    Guid PartnerId,
    VehicleStatus From,
    VehicleStatus To,
    VehicleTransition Transition,
    string? Reason,
    DateTime OccurredOnUtc) : IDomainEvent;

public sealed record VehicleRegisteredDomainEvent(
    Guid VehicleId,
    Guid PartnerId,
    VehicleClass Class,
    DateTime OccurredOnUtc) : IDomainEvent;

public sealed record VehicleDocumentAddedDomainEvent(
    Guid VehicleId,
    Guid DocumentId,
    VehicleDocumentType Type,
    DateOnly ExpiresOn,
    DateTime OccurredOnUtc) : IDomainEvent;
