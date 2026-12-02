using RentCar.Modules.Notifications.Domain;

namespace RentCar.Modules.Notifications.Application;

public sealed record InAppNotificationDto(Guid Id, string Topic, string Title, string Body, DateTime PostedAt, DateTime? ReadAt, bool IsRead);

public sealed record UnreadCountDto(int Unread);

public sealed record TopicDto(string Topic, string Audience, IReadOnlyList<NotificationChannel> DefaultChannels, bool IsCritical);

/// <param name="Locked">Critical (OTP, late return): cannot be switched off.</param>
public sealed record PreferenceDto(string Topic, IReadOnlyList<NotificationChannel> Channels, IReadOnlyList<NotificationChannel> DefaultChannels, bool IsCustomized, bool Locked);

public sealed record PreferenceRequest(IReadOnlyList<NotificationChannel> Channels);

public sealed record NotificationLogDto(
    Guid Id,
    string Topic,
    NotificationChannel Channel,
    Guid? RecipientUserId,
    string Destination,
    string Subject,
    string Body,
    string Language,
    DeliveryStatus Status,
    int Attempts,
    DateTime QueuedAt,
    DateTime? NextAttemptAt,
    DateTime? SentAt,
    string? LastError,
    string? ProviderReference,
    IReadOnlyList<string> Attachments,
    string IdempotencyKey);

public sealed record NotificationLogQuery(
    DeliveryStatus? Status = null,
    NotificationChannel? Channel = null,
    string? Topic = null,
    string? Destination = null,
    Guid? RecipientUserId = null,
    int Page = 1,
    int PageSize = 50);

public sealed record JobRunDto(int PickupReminders, int LateReturns, int Retried);

internal static class Mapping
{
    public static InAppNotificationDto ToDto(this InAppNotification n) => new(n.Id, n.Topic, n.Title, n.Body, n.PostedAt, n.ReadAt, n.IsRead);

    public static NotificationLogDto ToDto(this NotificationLog l) => new(
        l.Id, l.Topic, l.Channel, l.RecipientUserId, l.Destination, l.Subject, l.Body, l.Language, l.Status, l.Attempts,
        l.QueuedAt, l.NextAttemptAt, l.SentAt, l.LastError, l.ProviderReference, l.Attachments.Select(a => a.FileName).ToList(), l.IdempotencyKey);
}
