using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Notifications.Application.Dispatch;

/// <summary>
/// The real <see cref="INotificationSender"/> (replaces the stub): a message already written by another module (OTP code,
/// signed contract with its PDF, "no replacement car") on the channel it chose. It is logged like every delivery
/// (attempts, retries with backoff, admin resend), deduplicated by <see cref="NotificationMessage.IdempotencyKey"/>,
/// and sent at once. Preferences do not apply: the caller asked for this exact message.
/// </summary>
internal sealed class NotificationSender(
    INotificationStore store,
    NotificationDelivery delivery,
    AttachmentStore attachments,
    IUserContactDirectory users,
    IClock clock) : INotificationSender
{
    public async Task<Result> SendAsync(NotificationMessage message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message.Destination))
        {
            return Error.Validation("Notifications.NoDestination", "The message has no destination.");
        }

        var key = message.IdempotencyKey is { Length: > 0 } k
            ? $"direct|{k}|{message.Channel}|{message.Destination.Trim().ToLowerInvariant()}"
            : $"direct|{Guid.CreateVersion7():N}";
        if (await store.LogExistsAsync(key, cancellationToken)) return Result.Success(); // already sent

        var language = message.RecipientUserId is { } userId ? (await users.GetAsync(userId, cancellationToken))?.Language ?? "ro" : "ro";
        var stored = await attachments.SaveAsync(message.Attachments, cancellationToken);
        var log = NotificationLog.Queue(key, message.Topic, message.Channel, message.RecipientUserId, message.Destination.Trim(), message.Subject, message.Body,
            language, stored, clock.UtcNow);
        if ((await store.AddLogAsync(log, cancellationToken)).IsFailure) return Result.Success(); // concurrent duplicate

        var status = await delivery.DeliverAsync(log, cancellationToken);
        return status == DeliveryStatus.Abandoned
            ? Error.Failure("Notifications.NotDelivered", $"The {message.Channel} message could not be delivered: {log.LastError}")
            : Result.Success(); // Sent, or Failed and scheduled for a retry
    }
}
