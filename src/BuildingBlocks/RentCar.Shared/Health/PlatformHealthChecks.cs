using Microsoft.Extensions.Diagnostics.HealthChecks;
using RentCar.Shared.Jobs;
using RentCar.Shared.Outbox;

namespace RentCar.Shared.Health;

/// <summary>
/// Every module's outbox: Degraded when a message waits longer than 5 minutes (the processor is stuck or a handler keeps
/// failing) or messages were dead-lettered (they need a human); Unhealthy when an outbox cannot be read.
/// </summary>
internal sealed class OutboxHealthCheck(IEnumerable<IOutboxRegistration> outboxes, TimeProvider timeProvider) : IHealthCheck
{
    public static readonly TimeSpan MaxPendingAge = TimeSpan.FromMinutes(5);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var data = new Dictionary<string, object>();
        var problems = new List<string>();
        foreach (var outbox in outboxes)
        {
            var stats = await outbox.GetStatsAsync(cancellationToken);
            data[outbox.Module] = new { stats.Pending, stats.DeadLettered, stats.OldestPendingUtc };
            if (stats.DeadLettered > 0) problems.Add($"{outbox.Module}: {stats.DeadLettered} dead-lettered");
            if (stats.OldestPendingUtc is { } oldest && now - oldest > MaxPendingAge) problems.Add($"{outbox.Module}: pending since {oldest:O}");
        }

        return problems.Count == 0
            ? HealthCheckResult.Healthy("All outboxes are delivering.", data)
            : HealthCheckResult.Degraded(string.Join("; ", problems), data: data);
    }
}

/// <summary>Background jobs: Degraded when one has not run for 3 × its interval or its last run failed.</summary>
internal sealed class JobsHealthCheck(IJobMonitor jobs, TimeProvider timeProvider) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var snapshot = jobs.Snapshot();
        var data = snapshot.ToDictionary(j => j.Name, j => (object)new { j.LastRunUtc, j.LastSucceeded, j.LastError, ExpectedIntervalSeconds = j.ExpectedInterval.TotalSeconds });
        var problems = snapshot
            .Where(j => !j.LastSucceeded || now - j.LastRunUtc > j.ExpectedInterval * 3)
            .Select(j => j.LastSucceeded ? $"{j.Name}: no run since {j.LastRunUtc:O}" : $"{j.Name}: {j.LastError}")
            .ToList();

        return Task.FromResult(problems.Count == 0
            ? HealthCheckResult.Healthy($"{snapshot.Count} job(s) running.", data)
            : HealthCheckResult.Degraded(string.Join("; ", problems), data: data));
    }
}
