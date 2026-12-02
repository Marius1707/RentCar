using Microsoft.EntityFrameworkCore;
using RentCar.Shared.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Outbox;

namespace RentCar.Shared.Infrastructure;

/// <summary>
/// Base DbContext for modules:
/// <list type="bullet">
///   <item>stamps CreatedAt / UpdatedAt;</item>
///   <item>writes integration events (<see cref="IIntegrationEvent"/>) to the module's outbox table in the
///         same transaction as the aggregate — delivered later by the outbox processor;</item>
///   <item>dispatches the other (in-module) domain events right after the commit.</item>
/// </list>
/// </summary>
public abstract class ModuleDbContext(
    DbContextOptions options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : DbContext(options)
{
    /// <summary>Module mapping (schema, entities). The outbox table is added by the base class.</summary>
    protected abstract void ConfigureModel(ModelBuilder modelBuilder);

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureModel(modelBuilder);
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        StampAuditFields(now);

        var aggregates = ChangeTracker.Entries<AggregateRoot>()
            .Select(entry => entry.Entity)
            .Where(aggregate => aggregate.DomainEvents.Count > 0)
            .ToList();

        var events = aggregates.SelectMany(aggregate => aggregate.DomainEvents).ToList();
        aggregates.ForEach(aggregate => aggregate.ClearDomainEvents());

        // Same transaction as the aggregate: the event cannot be lost, nor published without the change.
        foreach (var integrationEvent in events.OfType<IIntegrationEvent>())
        {
            Set<OutboxMessage>().Add(OutboxMessage.From(integrationEvent, now));
        }

        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

        await domainEventDispatcher.DispatchAsync(events.Where(e => e is not IIntegrationEvent), cancellationToken);

        return result;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        throw new NotSupportedException("Use SaveChangesAsync so domain events can be dispatched.");

    /// <summary>Saves outbox bookkeeping only (no auditing, no event handling).</summary>
    internal Task<int> SaveOutboxAsync(CancellationToken cancellationToken) =>
        base.SaveChangesAsync(acceptAllChangesOnSuccess: true, cancellationToken);

    private void StampAuditFields(DateTime now)
    {
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Property(nameof(BaseEntity.CreatedAt)).CurrentValue = now;
                    break;
                case EntityState.Modified:
                    entry.Property(nameof(BaseEntity.UpdatedAt)).CurrentValue = now;
                    break;
            }
        }
    }
}
