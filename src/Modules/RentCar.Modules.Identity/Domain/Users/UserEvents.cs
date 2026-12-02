using RentCar.Shared.Auth;
using RentCar.Shared.Events;

namespace RentCar.Modules.Identity.Domain.Users;

public sealed record UserRegisteredDomainEvent(Guid UserId, string Email, UserRole Role, Guid? PartnerId, DateTime OccurredOnUtc) : IDomainEvent;

public sealed record ClientDocumentsVerifiedDomainEvent(Guid UserId, VerificationStatus Status, string? Note, Guid VerifiedBy, DateTime OccurredOnUtc) : IDomainEvent;

public sealed record ClientBlacklistChangedDomainEvent(Guid UserId, bool IsBlacklisted, string? Reason, DateTime OccurredOnUtc) : IDomainEvent;
