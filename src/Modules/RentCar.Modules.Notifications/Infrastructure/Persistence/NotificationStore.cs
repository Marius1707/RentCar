using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Notifications.Infrastructure.Persistence;

internal sealed class NotificationStore(NotificationsDbContext db) : INotificationStore
{
    public Task<bool> LogExistsAsync(string idempotencyKey, CancellationToken cancellationToken = default) =>
        db.Logs.AnyAsync(l => l.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task<Result> AddLogAsync(NotificationLog log, CancellationToken cancellationToken = default)
    {
        db.Logs.Add(log);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(log).State = EntityState.Detached;
            return Error.Conflict("Notifications.Duplicate", $"'{log.IdempotencyKey}' was already delivered.");
        }
    }

    public Task<NotificationLog?> GetLogAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Logs.FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

    public async Task<IReadOnlyList<NotificationLog>> ListDueAsync(DateTime utcNow, int take, CancellationToken cancellationToken = default) =>
        await db.Logs
            .Where(l => (l.Status == DeliveryStatus.Pending || l.Status == DeliveryStatus.Failed) && l.NextAttemptAt <= utcNow)
            .OrderBy(l => l.NextAttemptAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<PagedResult<NotificationLog>> SearchLogsAsync(NotificationLogQuery q, CancellationToken cancellationToken = default)
    {
        var query = db.Logs.AsNoTracking().AsQueryable();
        if (q.Status is { } status) query = query.Where(l => l.Status == status);
        if (q.Channel is { } channel) query = query.Where(l => l.Channel == channel);
        if (!string.IsNullOrWhiteSpace(q.Topic)) query = query.Where(l => l.Topic == q.Topic);
        if (!string.IsNullOrWhiteSpace(q.Destination)) query = query.Where(l => l.Destination.ToLower().Contains(q.Destination.ToLower()));
        if (q.RecipientUserId is { } userId) query = query.Where(l => l.RecipientUserId == userId);

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(l => l.QueuedAt).Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToListAsync(cancellationToken);
        return new PagedResult<NotificationLog>(items, q.Page, q.PageSize, total);
    }

    public Task<bool> InAppExistsForLogAsync(Guid logId, CancellationToken cancellationToken = default) =>
        db.InApp.AnyAsync(n => n.LogId == logId, cancellationToken);

    public void AddInApp(InAppNotification notification) => db.InApp.Add(notification);

    public Task<InAppNotification?> GetInAppAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.InApp.FirstOrDefaultAsync(n => n.Id == id, cancellationToken);

    public async Task<PagedResult<InAppNotification>> ListInAppAsync(Guid userId, bool unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = db.InApp.AsNoTracking().Where(n => n.UserId == userId);
        if (unreadOnly) query = query.Where(n => n.ReadAt == null);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(n => n.PostedAt).ThenByDescending(n => n.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<InAppNotification>(items, page, pageSize, total);
    }

    public Task<int> CountUnreadAsync(Guid userId, CancellationToken cancellationToken = default) =>
        db.InApp.CountAsync(n => n.UserId == userId && n.ReadAt == null, cancellationToken);

    public Task<int> MarkAllReadAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
        db.InApp.Where(n => n.UserId == userId && n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, utcNow).SetProperty(n => n.UpdatedAt, utcNow), cancellationToken);

    public async Task<IReadOnlyList<NotificationPreference>> ListPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await db.Preferences.Where(p => p.UserId == userId).ToListAsync(cancellationToken);

    public void AddPreference(NotificationPreference preference) => db.Preferences.Add(preference);

    public void RemovePreference(NotificationPreference preference) => db.Preferences.Remove(preference);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict("Notifications.Concurrency", "The record was changed by someone else; try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Error.Conflict("Notifications.Duplicate", "Already recorded.");
        }
    }
}
