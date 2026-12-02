using RentCar.Modules.Notifications.Application.Dispatch;
using RentCar.Modules.Notifications.Application.Jobs;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Notifications.Application;

/// <summary>What the controllers can do. Everything is scoped to the current user, except the admin operations.</summary>
public interface INotificationsApi
{
    Task<Result<PagedResult<InAppNotificationDto>>> ListMineAsync(bool unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default);

    Task<Result<UnreadCountDto>> CountUnreadAsync(CancellationToken cancellationToken = default);

    Task<Result<InAppNotificationDto>> MarkAsync(Guid id, bool read, CancellationToken cancellationToken = default);

    Task<Result<UnreadCountDto>> MarkAllReadAsync(CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<PreferenceDto>>> ListPreferencesAsync(CancellationToken cancellationToken = default);

    Task<Result<PreferenceDto>> SetPreferenceAsync(string topic, PreferenceRequest request, CancellationToken cancellationToken = default);

    IReadOnlyList<TopicDto> ListTopics();

    Task<Result<PagedResult<NotificationLogDto>>> SearchLogAsync(NotificationLogQuery query, CancellationToken cancellationToken = default);

    Task<Result<NotificationLogDto>> ResendAsync(Guid logId, CancellationToken cancellationToken = default);

    Task<Result<JobRunDto>> RunJobsAsync(CancellationToken cancellationToken = default);
}

internal sealed class NotificationsApi(
    INotificationStore store,
    PreferenceService preferences,
    NotificationDelivery delivery,
    ReminderService reminders,
    ICurrentUser currentUser,
    IClock clock) : INotificationsApi
{
    private static readonly Error Unauthenticated = Error.Unauthorized("Notifications.Unauthenticated", "Sign in first.");
    private static readonly Error AdminOnly = Error.Forbidden("Notifications.AdminOnly", "Only an administrator can do this.");

    private Audience MyAudience => currentUser.Role == UserRole.Client ? Audience.Client : Audience.Staff;

    public async Task<Result<PagedResult<InAppNotificationDto>>> ListMineAsync(bool unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId) return Unauthenticated;
        if (page < 1 || pageSize is < 1 or > 100) return Error.Validation("Notifications.Paging", "page ≥ 1, pageSize between 1 and 100.");

        var found = await store.ListInAppAsync(userId, unreadOnly, page, pageSize, cancellationToken);
        return new PagedResult<InAppNotificationDto>(found.Items.Select(n => n.ToDto()).ToList(), found.Page, found.PageSize, found.TotalCount);
    }

    public async Task<Result<UnreadCountDto>> CountUnreadAsync(CancellationToken cancellationToken = default) =>
        currentUser.UserId is { } userId ? new UnreadCountDto(await store.CountUnreadAsync(userId, cancellationToken)) : Unauthenticated;

    public async Task<Result<InAppNotificationDto>> MarkAsync(Guid id, bool read, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId) return Unauthenticated;
        var notification = await store.GetInAppAsync(id, cancellationToken);
        if (notification is null || notification.UserId != userId) return Error.NotFound("Notifications.NotFound", $"Notification {id} was not found.");

        if (read) notification.MarkRead(clock.UtcNow);
        else notification.MarkUnread();
        var saved = await store.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : notification.ToDto();
    }

    public async Task<Result<UnreadCountDto>> MarkAllReadAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId) return Unauthenticated;
        await store.MarkAllReadAsync(userId, clock.UtcNow, cancellationToken);
        return new UnreadCountDto(await store.CountUnreadAsync(userId, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<PreferenceDto>>> ListPreferencesAsync(CancellationToken cancellationToken = default) =>
        currentUser.UserId is { } userId ? Result<IReadOnlyList<PreferenceDto>>.Success(await preferences.ListAsync(userId, MyAudience, cancellationToken)) : Unauthenticated;

    public async Task<Result<PreferenceDto>> SetPreferenceAsync(string topic, PreferenceRequest request, CancellationToken cancellationToken = default) =>
        currentUser.UserId is { } userId ? await preferences.SetAsync(userId, MyAudience, topic, request.Channels, cancellationToken) : Unauthenticated;

    public IReadOnlyList<TopicDto> ListTopics() =>
        PreferenceService.TopicsFor(Audience.Client).Concat(PreferenceService.TopicsFor(Audience.Staff))
            .Select(t => new TopicDto(t.Topic, t.Audience.ToString(), t.Defaults.Channels().ToList(), t.IsCritical)).ToList();

    public async Task<Result<PagedResult<NotificationLogDto>>> SearchLogAsync(NotificationLogQuery query, CancellationToken cancellationToken = default)
    {
        if (currentUser.Role != UserRole.Admin) return AdminOnly;
        if (query.Page < 1 || query.PageSize is < 1 or > 200) return Error.Validation("Notifications.Paging", "page ≥ 1, pageSize between 1 and 200.");

        var found = await store.SearchLogsAsync(query, cancellationToken);
        return new PagedResult<NotificationLogDto>(found.Items.Select(l => l.ToDto()).ToList(), found.Page, found.PageSize, found.TotalCount);
    }

    public async Task<Result<NotificationLogDto>> ResendAsync(Guid logId, CancellationToken cancellationToken = default)
    {
        if (currentUser.Role != UserRole.Admin) return AdminOnly;
        var log = await store.GetLogAsync(logId, cancellationToken);
        if (log is null) return Error.NotFound("Notifications.LogNotFound", $"Delivery {logId} was not found.");

        var prepared = log.PrepareResend(clock.UtcNow);
        if (prepared.IsFailure) return prepared.Error;
        await delivery.DeliverAsync(log, cancellationToken);
        return log.ToDto();
    }

    public async Task<Result<JobRunDto>> RunJobsAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.Role != UserRole.Admin) return AdminOnly;
        var run = await reminders.RunAsync(cancellationToken);
        var retried = await delivery.RetryDueAsync(cancellationToken);
        return new JobRunDto(run.PickupReminders, run.LateReturns, retried);
    }
}
