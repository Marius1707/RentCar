using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Notifications.Application.Channels;
using RentCar.Modules.Notifications.Application.Observers;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Time;

namespace RentCar.Modules.Notifications.Application.Dispatch;

internal interface INotificationDispatcher
{
    /// <summary>Renders, filters by preferences, logs and delivers the event to each recipient; returns the number of new deliveries.</summary>
    Task<int> DispatchAsync(NotificationEvent notificationEvent, Audience audience, IReadOnlyList<Recipient> recipients, CancellationToken cancellationToken = default);
}

/// <summary>
/// From an observer's decision to the deliveries: for each recipient — the channels it wants (critical topics ignore the
/// preferences), the template in its language, one <see cref="NotificationLog"/> per channel with the idempotency key
/// <c>event | topic | recipient | channel</c> (already there → nothing is sent again), then the first attempt.
/// </summary>
internal sealed class NotificationDispatcher(
    INotificationStore store,
    PreferenceService preferences,
    NotificationDelivery delivery,
    IRealtimeNotifier realtime,
    IClock clock,
    IOptions<NotificationsOptions> options,
    ILogger<NotificationDispatcher> logger) : INotificationDispatcher
{
    public async Task<int> DispatchAsync(NotificationEvent e, Audience audience, IReadOnlyList<Recipient> recipients, CancellationToken cancellationToken = default)
    {
        var topic = TopicCatalog.Find(e.Topic, audience);
        if (topic is null || !TemplateCatalog.Exists(e.Topic, audience))
        {
            logger.LogWarning("No definition / template for {Topic} ({Audience}); nothing sent", e.Topic, audience);
            return 0;
        }

        var critical = topic.IsCritical || e.IsCritical;
        var sent = 0;
        foreach (var recipient in recipients.DistinctBy(r => r.Key))
        {
            var channels = recipient.UserId is { } userId
                ? await preferences.ChannelsForAsync(userId, topic, critical, cancellationToken)
                : ChannelSet.Email; // a mailbox without account
            if (channels == ChannelSet.None) continue;

            var data = new Dictionary<string, string>(e.Data) { ["Name"] = recipient.FullName };
            var rendered = TemplateCatalog.Render(e.Topic, audience, recipient.Language, data);

            foreach (var channel in channels.Channels())
            {
                var destination = channel switch
                {
                    NotificationChannel.InApp => recipient.UserId?.ToString(),
                    NotificationChannel.Email => recipient.Email,
                    NotificationChannel.Sms => recipient.Phone,
                    _ => null
                };
                if (string.IsNullOrWhiteSpace(destination)) continue;

                var key = $"{e.EventKey}|{e.Topic}|{recipient.Key}|{channel}";
                if (await store.LogExistsAsync(key, cancellationToken)) continue; // idempotency: this event was already delivered here

                var body = channel == NotificationChannel.Sms ? Shorten(rendered.Body, options.Value.Sms.MaxLength) : rendered.Body;
                var log = NotificationLog.Queue(key, e.Topic, channel, recipient.UserId, destination, rendered.Subject, body, rendered.Language, [], clock.UtcNow);
                if ((await store.AddLogAsync(log, cancellationToken)).IsFailure) continue; // a concurrent delivery took the key

                await delivery.DeliverAsync(log, cancellationToken);
                sent++;
            }
        }

        // Company dashboards refresh in real time (group partner:{id})
        if (sent > 0 && audience == Audience.Staff && e.PartnerId is { } partnerId)
        {
            await realtime.ToPartnerAsync(partnerId, e.Topic, TemplateCatalog.Render(e.Topic, audience, "ro", e.Data).Subject, cancellationToken);
        }

        return sent;
    }

    internal static string Shorten(string text, int max) => text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1), "…");
}
