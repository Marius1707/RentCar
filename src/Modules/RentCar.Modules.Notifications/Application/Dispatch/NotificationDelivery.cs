using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Notifications.Application.Channels;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Files;
using RentCar.Shared.Time;

namespace RentCar.Modules.Notifications.Application.Dispatch;

/// <summary>
/// One attempt to deliver a logged message through its channel (an <see cref="INotificationChannel"/> adapter), and the
/// bookkeeping: Sent, or Failed with exponential backoff (<c>Notifications:Retry</c>), or Abandoned after the last attempt
/// or on a permanent error. Exceptions of a channel count as transient failures.
/// </summary>
internal sealed class NotificationDelivery(
    IEnumerable<INotificationChannel> channels,
    INotificationStore store,
    IFileStorage files,
    IClock clock,
    IOptions<NotificationsOptions> options,
    ILogger<NotificationDelivery> logger)
{
    public async Task<DeliveryStatus> DeliverAsync(NotificationLog log, CancellationToken cancellationToken = default)
    {
        var retry = options.Value.Retry;
        var channel = channels.FirstOrDefault(c => c.Channel == log.Channel);
        ChannelResult result;
        if (channel is null)
        {
            result = ChannelResult.Rejected($"No {log.Channel} channel is configured.");
        }
        else
        {
            try
            {
                var attachments = new List<NotificationAttachment>();
                foreach (var a in log.Attachments)
                {
                    var content = await files.ReadAsync(a.StorageKey, cancellationToken) ?? throw new InvalidOperationException($"Attachment {a.FileName} is missing.");
                    attachments.Add(new NotificationAttachment(a.FileName, a.ContentType, content));
                }

                result = await channel.SendAsync(new ChannelMessage(log.Id, log.Topic, log.Channel, log.RecipientUserId, log.Destination, log.Subject, log.Body,
                    log.Language, attachments), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = ChannelResult.Transient($"{ex.GetType().Name}: {ex.Message}");
            }
        }

        var now = clock.UtcNow;
        if (result.Succeeded)
        {
            log.MarkSent(result.ProviderReference, now);
        }
        else
        {
            log.MarkFailed(result.Error ?? "unknown error", result.Permanent, now, Math.Max(1, retry.MaxAttempts),
                TimeSpan.FromSeconds(Math.Max(1, retry.BaseDelaySeconds)), TimeSpan.FromMinutes(Math.Max(1, retry.MaxDelayMinutes)));
            logger.LogWarning("{Channel} to {Destination} ({Topic}) failed, attempt {Attempt}: {Error} → {Status}",
                log.Channel, log.Destination, log.Topic, log.Attempts, log.LastError, log.Status);
        }

        var saved = await store.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) logger.LogWarning("Delivery state of {LogId} not saved: {Error}", log.Id, saved.Error.Message);
        return log.Status;
    }

    /// <summary>The retry job: every failed message whose next attempt is due.</summary>
    public async Task<int> RetryDueAsync(CancellationToken cancellationToken = default)
    {
        var due = await store.ListDueAsync(clock.UtcNow, Math.Max(1, options.Value.Retry.BatchSize), cancellationToken);
        foreach (var log in due)
        {
            await DeliverAsync(log, cancellationToken);
        }

        return due.Count;
    }
}

/// <summary>Attachments are kept in <see cref="IFileStorage"/> so a retry (or an admin resend) can send them again.</summary>
internal sealed class AttachmentStore(IFileStorage files)
{
    public async Task<IReadOnlyList<StoredAttachment>> SaveAsync(IReadOnlyList<NotificationAttachment>? attachments, CancellationToken cancellationToken = default)
    {
        if (attachments is not { Count: > 0 }) return [];
        var stored = new List<StoredAttachment>();
        foreach (var a in attachments)
        {
            var file = await files.SaveAsync("notifications/attachments", a.FileName, a.ContentType, a.Content, cancellationToken);
            stored.Add(new StoredAttachment(a.FileName, a.ContentType, file.Key));
        }

        return stored;
    }
}
