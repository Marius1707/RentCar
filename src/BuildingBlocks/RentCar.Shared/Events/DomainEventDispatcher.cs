using Microsoft.Extensions.DependencyInjection;

namespace RentCar.Shared.Events;

/// <summary>
/// In-process dispatcher (no MediatR). Resolves all <see cref="IDomainEventHandler{TEvent}"/>
/// for the runtime type of each event from the current DI scope and awaits them in order.
/// </summary>
internal sealed class DomainEventDispatcher(IServiceProvider serviceProvider) : IDomainEventDispatcher
{
    public async Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default)
    {
        foreach (var domainEvent in domainEvents)
        {
            var invokerType = typeof(HandlerInvoker<>).MakeGenericType(domainEvent.GetType());
            var invoker = (HandlerInvoker)Activator.CreateInstance(invokerType)!;
            await invoker.InvokeAsync(domainEvent, serviceProvider, cancellationToken);
        }
    }

    private abstract class HandlerInvoker
    {
        public abstract Task InvokeAsync(IDomainEvent domainEvent, IServiceProvider services, CancellationToken cancellationToken);
    }

    private sealed class HandlerInvoker<TEvent> : HandlerInvoker
        where TEvent : IDomainEvent
    {
        public override async Task InvokeAsync(IDomainEvent domainEvent, IServiceProvider services, CancellationToken cancellationToken)
        {
            foreach (var handler in services.GetServices<IDomainEventHandler<TEvent>>())
            {
                await handler.HandleAsync((TEvent)domainEvent, cancellationToken);
            }
        }
    }
}
