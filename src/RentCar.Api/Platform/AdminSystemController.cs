using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RentCar.Shared.Auth;
using RentCar.Shared.Jobs;
using RentCar.Shared.Outbox;

namespace RentCar.Api.Platform;

/// <summary>A configuration value shown to the Admin (secrets are never listed).</summary>
public sealed record SettingDto(string Section, string Key, string? Value);

public sealed record JobStatusDto(string Name, DateTime LastRunUtc, double ExpectedIntervalSeconds, bool LastSucceeded, string? LastError, bool Late);

public sealed record OutboxRetryResult(string Module, int Requeued);

/// <summary>
/// The platform's system view for the Admin: every module's outbox (waiting and dead-lettered messages, manual retry), the
/// background jobs and their last run, and the effective settings (read-only, without secrets). Composed in the host: it
/// spans every module through the shared kernel's registrations.
/// </summary>
[ApiController]
[Route("api/admin/system")]
[Produces("application/json")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminSystemController(IEnumerable<IOutboxRegistration> outboxes, IJobMonitor jobs, IConfiguration configuration, TimeProvider time) : ControllerBase
{
    /// <summary>Configuration sections shown in the settings page.</summary>
    internal static readonly string[] SettingSections =
    [
        "Clock", "Booking", "Pricing", "Payments", "Contracts", "Inspections", "Maintenance", "Notifications", "Reporting", "Outbox",
        "Identity:Security", "Identity:Privacy", "Identity:Loyalty", "RateLimiting", "Cors", "FileStorage"
    ];

    /// <summary>Keys never shown, whatever the section.</summary>
    private static readonly string[] SecretParts = ["password", "secret", "key", "token", "connection", "apikey", "credential"];

    [HttpGet("outbox")]
    [ProducesResponseType<IReadOnlyList<OutboxStats>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Outbox(CancellationToken ct)
    {
        var stats = new List<OutboxStats>();
        foreach (var outbox in outboxes.OrderBy(o => o.Module)) stats.Add(await outbox.GetStatsAsync(ct));
        return Ok(stats);
    }

    /// <summary>The undelivered messages of a module: dead-lettered (deadLettered=true) or still waiting.</summary>
    [HttpGet("outbox/{module}/messages")]
    [ProducesResponseType<IReadOnlyList<OutboxMessageDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Messages(string module, [FromQuery] bool deadLettered = true, [FromQuery] int take = 100, CancellationToken ct = default) =>
        Find(module) is { } outbox ? Ok(await outbox.ListAsync(deadLettered, take, ct)) : ModuleNotFound(module);

    [HttpPost("outbox/{module}/messages/{messageId:guid}/retry")]
    [ProducesResponseType<OutboxRetryResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Retry(string module, Guid messageId, CancellationToken ct)
    {
        if (Find(module) is not { } outbox) return ModuleNotFound(module);
        return await outbox.RetryAsync(messageId, ct)
            ? Ok(new OutboxRetryResult(outbox.Module, 1))
            : Problem(statusCode: StatusCodes.Status404NotFound, title: "Outbox.MessageNotFound", detail: $"No undelivered message '{messageId}' in the {outbox.Module} outbox.");
    }

    /// <summary>Puts every dead-lettered message of the module back in the queue.</summary>
    [HttpPost("outbox/{module}/retry-dead-lettered")]
    [ProducesResponseType<OutboxRetryResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RetryAll(string module, CancellationToken ct) =>
        Find(module) is { } outbox ? Ok(new OutboxRetryResult(outbox.Module, await outbox.RetryDeadLetteredAsync(ct))) : ModuleNotFound(module);

    /// <summary>The background jobs (outbox polling, reminders, alerts, retention …) and their last run; late = no run for 3 intervals.</summary>
    [HttpGet("jobs")]
    [ProducesResponseType<IReadOnlyList<JobStatusDto>>(StatusCodes.Status200OK)]
    public IActionResult Jobs()
    {
        var now = time.GetUtcNow().UtcDateTime;
        return Ok(jobs.Snapshot().Select(j => new JobStatusDto(j.Name, j.LastRunUtc, j.ExpectedInterval.TotalSeconds, j.LastSucceeded, j.LastError,
            now - j.LastRunUtc > j.ExpectedInterval * 3)).ToList());
    }

    /// <summary>The effective settings of the platform (appsettings + environment), read-only; secrets are left out.</summary>
    [HttpGet("settings")]
    [ProducesResponseType<IReadOnlyList<SettingDto>>(StatusCodes.Status200OK)]
    public IActionResult Settings() => Ok(ReadSettings(configuration));

    internal static IReadOnlyList<SettingDto> ReadSettings(IConfiguration configuration) =>
        SettingSections
            .SelectMany(section => configuration.GetSection(section).AsEnumerable(makePathsRelative: true)
                .Where(kv => kv.Value is not null && !IsSecret(kv.Key))
                .Select(kv => new SettingDto(section, kv.Key, kv.Value)))
            .OrderBy(s => s.Section).ThenBy(s => s.Key)
            .ToList();

    internal static bool IsSecret(string key) => SecretParts.Any(p => key.Contains(p, StringComparison.OrdinalIgnoreCase));

    private IOutboxRegistration? Find(string module) => outboxes.FirstOrDefault(o => string.Equals(o.Module, module, StringComparison.OrdinalIgnoreCase));

    private ObjectResult ModuleNotFound(string module) =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Outbox.ModuleNotFound", detail: $"No outbox named '{module}'.");
}
