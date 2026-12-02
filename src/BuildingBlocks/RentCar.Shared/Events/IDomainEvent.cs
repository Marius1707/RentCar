namespace RentCar.Shared.Events;

/// <summary>Something meaningful that happened in the domain.</summary>
public interface IDomainEvent
{
    DateTime OccurredOnUtc { get; }
}

/// <summary>Handles one type of domain event. Register implementations in DI (scoped).</summary>
public interface IDomainEventHandler<in TEvent>
    where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken cancellationToken = default);
}

/// <summary>Sends domain events to every registered <see cref="IDomainEventHandler{TEvent}"/>.</summary>
public interface IDomainEventDispatcher
{
    Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default);
}
