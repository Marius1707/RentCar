using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Notifications.Domain;

public enum DeliveryStatus
{
    Pending,
    Sent,

    /// <summary>Last attempt failed; another one is scheduled.</summary>
    Failed,

    /// <summary>Gave up (permanent error or too many attempts).</summary>
    Abandoned
}

public sealed record StoredAttachment(string FileName, string ContentType, string StorageKey);

/// <summary>
/// One message to one destination on one channel, and what happened to it (spec reliability rules): status, attempts,
/// last error, next attempt. The idempotency key is unique — the same event never sends the same message twice.
/// OTP bodies are kept only until delivered.
/// </summary>
public sealed class NotificationLog : AggregateRoot
{
    private NotificationLog()
    {
        // EF Core
    }

    private NotificationLog(string idempotencyKey, string topic, NotificationChannel channel, Guid? recipientUserId, string destination,
        string subject, string body, string language, IReadOnlyList<StoredAttachment> attachments, DateTime utcNow)
    {
        IdempotencyKey = idempotencyKey;
        Topic = topic;
        Channel = channel;
        RecipientUserId = recipientUserId;
        Destination = destination;
        Subject = subject;
        Body = body;
        Language = language;
        Attachments = attachments;
        Status = DeliveryStatus.Pending;
        NextAttemptAt = utcNow + InlineLease; // the inline attempt goes first; the retry job takes over if it never finishes
        QueuedAt = utcNow;
    }

    /// <summary>How long a freshly queued message is left to the inline attempt before the retry job may pick it up.</summary>
    public static readonly TimeSpan InlineLease = TimeSpan.FromMinutes(1);

    public string IdempotencyKey { get; private set; } = null!;

    public string Topic { get; private set; } = null!;

    public NotificationChannel Channel { get; private set; }

    public Guid? RecipientUserId { get; private set; }

    /// <summary>E-mail address, phone number, or the user id for in-app.</summary>
    public string Destination { get; private set; } = null!;

    public string Subject { get; private set; } = null!;

    public string Body { get; private set; } = null!;

    public bool BodyErased { get; private set; }

    public string Language { get; private set; } = "ro";

    public IReadOnlyList<StoredAttachment> Attachments { get; private set; } = [];

    public DeliveryStatus Status { get; private set; }

    public int Attempts { get; private set; }

    public DateTime QueuedAt { get; private set; }

    public DateTime? NextAttemptAt { get; private set; }

    public DateTime? SentAt { get; private set; }

    public string? LastError { get; private set; }

    public string? ProviderReference { get; private set; }

    public static NotificationLog Queue(string idempotencyKey, string topic, NotificationChannel channel, Guid? recipientUserId, string destination,
        string subject, string body, string language, IReadOnlyList<StoredAttachment> attachments, DateTime utcNow) =>
        new(idempotencyKey, topic, channel, recipientUserId, destination, subject, body, language, attachments, utcNow);

    public bool IsDue(DateTime utcNow) => Status is DeliveryStatus.Pending or DeliveryStatus.Failed && NextAttemptAt <= utcNow;

    /// <summary>Erasure of the recipient: who it went to and what it said are removed; the fact that a message was sent stays (audit).</summary>
    public bool ForgetRecipient()
    {
        if (BodyErased && Destination == ErasedMarker) return false;
        Destination = ErasedMarker;
        Subject = ErasedMarker;
        Body = string.Empty;
        BodyErased = true;
        return true;
    }

    public const string ErasedMarker = "(date șterse)";

    public void MarkSent(string? providerReference, DateTime utcNow)
    {
        Attempts++;
        Status = DeliveryStatus.Sent;
        SentAt = utcNow;
        NextAttemptAt = null;
        LastError = null;
        ProviderReference = providerReference;
        EraseSecretBody();
    }

    /// <summary>Exponential backoff: base × 2^(attempt − 1), capped; abandoned after <paramref name="maxAttempts"/> or on a permanent error.</summary>
    public void MarkFailed(string error, bool permanent, DateTime utcNow, int maxAttempts, TimeSpan baseDelay, TimeSpan maxDelay)
    {
        Attempts++;
        LastError = error.Length > 500 ? error[..500] : error;
        if (permanent || Attempts >= maxAttempts)
        {
            Status = DeliveryStatus.Abandoned;
            NextAttemptAt = null;
            EraseSecretBody();
            return;
        }

        Status = DeliveryStatus.Failed;
        var delay = TimeSpan.FromTicks(Math.Min(maxDelay.Ticks, baseDelay.Ticks * (1L << Math.Min(Attempts - 1, 30))));
        NextAttemptAt = utcNow + delay;
    }

    /// <summary>Admin: send it again now (a sent message is sent once more; the attempt counter goes on).</summary>
    public Result PrepareResend(DateTime utcNow)
    {
        if (BodyErased) return Error.Conflict("Notifications.CannotResend", "The content of this message (a one-time code) is no longer kept.");
        Status = DeliveryStatus.Pending;
        NextAttemptAt = utcNow;
        return Result.Success();
    }

    private void EraseSecretBody()
    {
        if (Topic != NotificationTopics.Otp) return;
        Body = "[cod OTP șters după trimitere]";
        BodyErased = true;
    }
}

/// <summary>A notification shown in the application (spec §9: in-app, real time).</summary>
public sealed class InAppNotification : BaseEntity
{
    private InAppNotification()
    {
        // EF Core
    }

    public InAppNotification(Guid logId, Guid userId, string topic, string title, string body, DateTime utcNow)
    {
        LogId = logId;
        UserId = userId;
        Topic = topic;
        Title = title;
        Body = body;
        PostedAt = utcNow;
    }

    /// <summary>The delivery it came from (one in-app notification per delivery, even if retried).</summary>
    public Guid LogId { get; private set; }

    public Guid UserId { get; private set; }

    public string Topic { get; private set; } = null!;

    public string Title { get; private set; } = null!;

    public string Body { get; private set; } = null!;

    public DateTime PostedAt { get; private set; }

    public DateTime? ReadAt { get; private set; }

    public bool IsRead => ReadAt is not null;

    public void MarkRead(DateTime utcNow) => ReadAt ??= utcNow;

    public void MarkUnread() => ReadAt = null;
}

/// <summary>The channels a user wants for a topic (only the overrides are stored; the rest use the defaults).</summary>
public sealed class NotificationPreference : BaseEntity
{
    private NotificationPreference()
    {
        // EF Core
    }

    public NotificationPreference(Guid userId, string topic, ChannelSet channels)
    {
        UserId = userId;
        Topic = topic;
        Channels = channels;
    }

    public Guid UserId { get; private set; }

    public string Topic { get; private set; } = null!;

    public ChannelSet Channels { get; private set; }

    public void Change(ChannelSet channels) => Channels = channels;
}
