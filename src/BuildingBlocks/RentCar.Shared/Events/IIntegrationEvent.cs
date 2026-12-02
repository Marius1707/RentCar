namespace RentCar.Shared.Events;

/// <summary>
/// An event that leaves its module. It is not dispatched in-process at save time: <c>ModuleDbContext</c>
/// writes it to the module's outbox table in the same transaction as the aggregate, and the outbox
/// processor delivers it later (at least once, with retries). Handlers must therefore be idempotent.
/// </summary>
public interface IIntegrationEvent : IDomainEvent;
