using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Notifications.Application;

/// <summary>Persistence of the Notifications module (schema "notifications").</summary>
internal interface INotificationStore
{
    Task<bool> LogExistsAsync(string idempotencyKey, CancellationToken cancellationToken = default);

    /// <summary>Saves a new log entry at once; a Conflict when the idempotency key is already taken (sent by a concurrent delivery).</summary>
    Task<Result> AddLogAsync(NotificationLog log, CancellationToken cancellationToken = default);

    Task<NotificationLog?> GetLogAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationLog>> ListDueAsync(DateTime utcNow, int take, CancellationToken cancellationToken = default);

    Task<PagedResult<NotificationLog>> SearchLogsAsync(NotificationLogQuery query, CancellationToken cancellationToken = default);

    Task<bool> InAppExistsForLogAsync(Guid logId, CancellationToken cancellationToken = default);

    void AddInApp(InAppNotification notification);

    Task<InAppNotification?> GetInAppAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<InAppNotification>> ListInAppAsync(Guid userId, bool unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default);

    Task<int> CountUnreadAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<int> MarkAllReadAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationPreference>> ListPreferencesAsync(Guid userId, CancellationToken cancellationToken = default);

    void AddPreference(NotificationPreference preference);

    void RemovePreference(NotificationPreference preference);

    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}
