using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Notifications.Api;

/// <summary>The current user's in-app notifications (real time: SignalR hub /hubs/notifications).</summary>
[ApiController]
[Route("api/notifications/me")]
[Produces("application/json")]
[Authorize]
public sealed class MyNotificationsController(INotificationsApi notifications) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<InAppNotificationDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] bool unreadOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Respond(await notifications.ListMineAsync(unreadOnly, page, pageSize, ct));

    [HttpGet("unread-count")]
    [ProducesResponseType<UnreadCountDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Unread(CancellationToken ct) => Respond(await notifications.CountUnreadAsync(ct));

    [HttpPost("{id:guid}/read")]
    [ProducesResponseType<InAppNotificationDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct) => Respond(await notifications.MarkAsync(id, read: true, ct));

    [HttpPost("{id:guid}/unread")]
    [ProducesResponseType<InAppNotificationDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Unread(Guid id, CancellationToken ct) => Respond(await notifications.MarkAsync(id, read: false, ct));

    [HttpPost("read-all")]
    [ProducesResponseType<UnreadCountDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ReadAll(CancellationToken ct) => Respond(await notifications.MarkAllReadAsync(ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>Which channels the current user receives for each kind of notification (OTP and critical alerts are locked).</summary>
[ApiController]
[Route("api/notifications")]
[Produces("application/json")]
[Authorize]
public sealed class NotificationPreferencesController(INotificationsApi notifications) : ControllerBase
{
    [HttpGet("preferences")]
    [ProducesResponseType<IReadOnlyList<PreferenceDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => Respond(await notifications.ListPreferencesAsync(ct));

    /// <summary>Channels for a topic, e.g. {"channels":["InApp"]}; an empty list switches it off; the defaults reset it.</summary>
    [HttpPut("preferences/{topic}")]
    [ProducesResponseType<PreferenceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Set(string topic, PreferenceRequest request, CancellationToken ct) =>
        Respond(await notifications.SetPreferenceAsync(topic, request, ct));

    [HttpGet("topics")]
    [ProducesResponseType<IReadOnlyList<TopicDto>>(StatusCodes.Status200OK)]
    public IActionResult Topics() => Ok(notifications.ListTopics());

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>Admin: every delivery (channel, destination, status, attempts, error), manual resend, jobs on demand.</summary>
[ApiController]
[Route("api/notifications/admin")]
[Produces("application/json")]
[Authorize(Roles = Roles.Admin)]
public sealed class NotificationAdminController(INotificationsApi notifications) : ControllerBase
{
    [HttpGet("log")]
    [ProducesResponseType<PagedResult<NotificationLogDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Log([FromQuery] DeliveryStatus? status, [FromQuery] NotificationChannel? channel, [FromQuery] string? topic,
        [FromQuery] string? destination, [FromQuery] Guid? recipientUserId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        Respond(await notifications.SearchLogAsync(new NotificationLogQuery(status, channel, topic, destination, recipientUserId, page, pageSize), ct));

    [HttpPost("log/{id:guid}/resend")]
    [ProducesResponseType<NotificationLogDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Resend(Guid id, CancellationToken ct) => Respond(await notifications.ResendAsync(id, ct));

    /// <summary>Runs the reminder / late-return job and the retries now.</summary>
    [HttpPost("jobs/run")]
    [ProducesResponseType<JobRunDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RunJobs(CancellationToken ct) => Respond(await notifications.RunJobsAsync(ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}
