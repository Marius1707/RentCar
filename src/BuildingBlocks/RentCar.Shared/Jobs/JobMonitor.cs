using System.Collections.Concurrent;

namespace RentCar.Shared.Jobs;

/// <param name="ExpectedInterval">How often the job is supposed to run; a heartbeat older than 3 × this is "stale".</param>
public sealed record JobStatus(string Name, DateTime LastRunUtc, TimeSpan ExpectedInterval, bool LastSucceeded, string? LastError);

/// <summary>Background jobs report each run here; the "jobs" health check reads it. Registered once per application (DI).</summary>
public interface IJobMonitor
{
    /// <param name="error">Null when the run succeeded.</param>
    void Beat(string job, TimeSpan expectedInterval, string? error = null);

    IReadOnlyList<JobStatus> Snapshot();
}

internal sealed class JobMonitor(TimeProvider timeProvider) : IJobMonitor
{
    private readonly ConcurrentDictionary<string, JobStatus> _jobs = new();

    public void Beat(string job, TimeSpan expectedInterval, string? error = null) =>
        _jobs[job] = new JobStatus(job, timeProvider.GetUtcNow().UtcDateTime, expectedInterval, error is null, error);

    public IReadOnlyList<JobStatus> Snapshot() => _jobs.Values.OrderBy(j => j.Name).ToList();
}
