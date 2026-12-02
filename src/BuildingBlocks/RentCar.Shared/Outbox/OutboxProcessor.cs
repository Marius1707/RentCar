using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Shared.Events;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RentCar.Shared.Infrastructure;
using RentCar.Shared.Jobs;

namespace RentCar.Shared.Outbox;

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public double PollingIntervalSeconds { get; set; } = 2;

    public int BatchSize { get; set; } = 50;

    public int MaxAttempts { get; set; } = 10;

    public int MaxRetryDelaySeconds { get; set; } = 300;
}

/// <summary>Where a module's outbox lives. One implementation per module DbContext.</summary>
public interface IOutboxStore
{
    Task<IReadOnlyList<OutboxMessage>> GetDueAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The outbox of a module's DbContext. Safe with several instances of the application: the batch is read with
/// <c>FOR UPDATE SKIP LOCKED</c> inside a transaction kept until <see cref="SaveAsync"/>, so another instance polling at the
/// same time skips the rows being delivered instead of delivering them a second time.
/// </summary>
internal sealed class EfOutboxStore<TContext>(TContext dbContext) : IOutboxStore
    where TContext : ModuleDbContext
{
    private IDbContextTransaction? _transaction;

    public async Task<IReadOnlyList<OutboxMessage>> GetDueAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken)
    {
        _transaction ??= await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var sql =
            "SELECT * FROM " + OutboxTable.Of(dbContext) +
            " WHERE \"ProcessedOnUtc\" IS NULL AND NOT \"IsDeadLettered\" AND \"NextAttemptAtUtc\" <= {0}" +
            " ORDER BY \"OccurredOnUtc\", \"Id\" LIMIT {1} FOR UPDATE SKIP LOCKED";
        return await dbContext.Set<OutboxMessage>().FromSqlRaw(sql, utcNow, batchSize).ToListAsync(cancellationToken);
    }

    // Bookkeeping only: bypasses ModuleDbContext's event handling. Commits the batch and releases the row locks.
    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        await dbContext.SaveOutboxAsync(cancellationToken);
        if (_transaction is not null)
        {
            await _transaction.CommitAsync(cancellationToken);
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }
}

internal static class OutboxTable
{
    public static string Of(DbContext dbContext)
    {
        var entity = dbContext.Model.FindEntityType(typeof(OutboxMessage))!;
        return $"\"{entity.GetSchema()}\".\"{entity.GetTableName()}\"";
    }
}

/// <summary>
/// Delivers due outbox messages. Each message is dispatched in its own DI scope (fresh DbContexts for the
/// handlers); a failure is recorded on the message and retried later with backoff — delivery is at least once.
/// </summary>
public sealed class OutboxProcessor(
    IOutboxStore store,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    OutboxOptions options,
    ILogger logger)
{
    /// <returns>Number of messages delivered.</returns>
    public async Task<int> ProcessAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var due = await store.GetDueAsync(now, options.BatchSize, cancellationToken);
        if (due.Count == 0)
        {
            return 0;
        }

        var delivered = 0;
        foreach (var message in due)
        {
            try
            {
                var integrationEvent = message.Deserialize();
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IDomainEventDispatcher>().DispatchAsync([integrationEvent], cancellationToken);

                message.MarkProcessed(timeProvider.GetUtcNow().UtcDateTime);
                delivered++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.MarkFailed(ex.Message, timeProvider.GetUtcNow().UtcDateTime, options.MaxAttempts, TimeSpan.FromSeconds(options.MaxRetryDelaySeconds));
                logger.Log(message.IsDeadLettered ? LogLevel.Error : LogLevel.Warning, ex,
                    "Outbox message {MessageId} ({Type}) failed, attempt {Attempt}{DeadLetter}.",
                    message.Id, message.Type, message.Attempts, message.IsDeadLettered ? " — dead-lettered" : string.Empty);
            }
        }

        await store.SaveAsync(cancellationToken);
        return delivered;
    }
}

/// <summary>Counters of a module's outbox (health checks).</summary>
public sealed record OutboxStats(string Module, int Pending, int DeadLettered, DateTime? OldestPendingUtc);

/// <summary>One module's outbox, as registered by <see cref="OutboxServiceCollectionExtensions.AddOutbox{TContext}"/>.</summary>
public interface IOutboxRegistration
{
    string Module { get; }

    /// <summary>Delivers due messages until a batch comes back short; returns how many were delivered.</summary>
    Task<int> DrainAsync(CancellationToken cancellationToken = default);

    Task<OutboxStats> GetStatsAsync(CancellationToken cancellationToken = default);
}

internal sealed class OutboxRegistration<TContext>(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxRegistration<TContext>> logger) : IOutboxRegistration
    where TContext : ModuleDbContext
{
    public string Module => typeof(TContext).Name.Replace("DbContext", string.Empty);

    public async Task<int> DrainAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var store = new EfOutboxStore<TContext>(scope.ServiceProvider.GetRequiredService<TContext>());
        var processor = new OutboxProcessor(store, scopeFactory, timeProvider, options.Value, logger);

        var total = 0;
        int delivered;
        do
        {
            delivered = await processor.ProcessAsync(cancellationToken);
            total += delivered;
        }
        while (delivered >= options.Value.BatchSize);

        return total;
    }

    public async Task<OutboxStats> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var messages = scope.ServiceProvider.GetRequiredService<TContext>().Set<OutboxMessage>().AsNoTracking();
        var pending = messages.Where(m => m.ProcessedOnUtc == null && !m.IsDeadLettered);
        return new OutboxStats(
            Module,
            await pending.CountAsync(cancellationToken),
            await messages.CountAsync(m => m.IsDeadLettered, cancellationToken),
            await pending.OrderBy(m => m.OccurredOnUtc).Select(m => (DateTime?)m.OccurredOnUtc).FirstOrDefaultAsync(cancellationToken));
    }
}

/// <summary>Delivers every module's due outbox messages now (used by the demo seed, which runs without the background services).</summary>
public interface IOutboxDrainer
{
    /// <summary>Repeats until no module has anything left to deliver (handlers may raise new events); returns the number delivered.</summary>
    Task<int> DrainAllAsync(CancellationToken cancellationToken = default);
}

internal sealed class OutboxDrainer(IEnumerable<IOutboxRegistration> registrations) : IOutboxDrainer
{
    public async Task<int> DrainAllAsync(CancellationToken cancellationToken = default)
    {
        var total = 0;
        for (var round = 0; round < 20; round++)
        {
            var delivered = 0;
            foreach (var registration in registrations) delivered += await registration.DrainAsync(cancellationToken);
            total += delivered;
            if (delivered == 0) break;
        }

        return total;
    }
}

/// <summary>Polls one module's outbox and reports a heartbeat (health check "jobs").</summary>
internal sealed class OutboxBackgroundService<TContext>(
    OutboxRegistration<TContext> registration,
    IOptions<OutboxOptions> options,
    IJobMonitor jobs,
    ILogger<OutboxBackgroundService<TContext>> logger) : BackgroundService
    where TContext : ModuleDbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(options.Value.PollingIntervalSeconds);
        var job = $"outbox:{registration.Module}";
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await registration.DrainAsync(stoppingToken);
                jobs.Beat(job, interval);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                jobs.Beat(job, interval, ex.Message);
                logger.LogError(ex, "Outbox polling of {Context} failed.", typeof(TContext).Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

public static class OutboxServiceCollectionExtensions
{
    /// <summary>Delivers the integration events a module's DbContext writes to its outbox (polling job, drainer, health check).</summary>
    public static IServiceCollection AddOutbox<TContext>(this IServiceCollection services)
        where TContext : ModuleDbContext
    {
        services.TryAddSingleton<OutboxRegistration<TContext>>();
        services.AddSingleton<IOutboxRegistration>(sp => sp.GetRequiredService<OutboxRegistration<TContext>>());
        services.TryAddSingleton<IOutboxDrainer, OutboxDrainer>();
        services.AddHostedService<OutboxBackgroundService<TContext>>();
        return services;
    }
}
