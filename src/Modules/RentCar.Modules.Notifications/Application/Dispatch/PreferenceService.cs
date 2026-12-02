using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Notifications.Application.Dispatch;

/// <summary>
/// Which channels a user receives for a topic: the stored override, or the topic's defaults. Critical topics (OTP, late
/// return, critical alerts) always use their defaults and cannot be changed.
/// </summary>
internal sealed class PreferenceService(INotificationStore store)
{
    public async Task<ChannelSet> ChannelsForAsync(Guid userId, TopicDefinition topic, bool critical, CancellationToken cancellationToken = default)
    {
        if (critical) return topic.Defaults;
        var stored = (await store.ListPreferencesAsync(userId, cancellationToken)).FirstOrDefault(p => p.Topic == topic.Topic);
        return stored?.Channels ?? topic.Defaults;
    }

    private static readonly string[] StaffAlso = [NotificationTopics.BookingCancelled, NotificationTopics.BookingNoShow, NotificationTopics.LateReturn];

    public static IReadOnlyList<TopicDefinition> TopicsFor(Audience audience)
    {
        var topics = TopicCatalog.All.Where(t => t.Audience == audience).ToList();
        if (audience == Audience.Staff) topics.AddRange(StaffAlso.Select(t => TopicCatalog.Find(t, Audience.Staff)!));
        return topics;
    }

    public async Task<IReadOnlyList<PreferenceDto>> ListAsync(Guid userId, Audience audience, CancellationToken cancellationToken = default)
    {
        var stored = await store.ListPreferencesAsync(userId, cancellationToken);
        return TopicsFor(audience).Select(t =>
        {
            var own = stored.FirstOrDefault(p => p.Topic == t.Topic);
            var channels = t.IsCritical ? t.Defaults : own?.Channels ?? t.Defaults;
            return new PreferenceDto(t.Topic, channels.Channels().ToList(), t.Defaults.Channels().ToList(), own is not null && !t.IsCritical, t.IsCritical);
        }).ToList();
    }

    public async Task<Result<PreferenceDto>> SetAsync(Guid userId, Audience audience, string topic, IReadOnlyList<NotificationChannel>? channels, CancellationToken cancellationToken = default)
    {
        var definition = TopicsFor(audience).FirstOrDefault(t => t.Topic == topic);
        if (definition is null) return Error.NotFound("Notifications.UnknownTopic", $"There is no notification '{topic}' for this account.");
        if (definition.IsCritical)
        {
            return Error.Validation("Notifications.CriticalTopic", $"'{topic}' is a critical notification and cannot be changed or switched off.");
        }

        var wanted = ChannelSets.From(channels ?? []);
        var stored = (await store.ListPreferencesAsync(userId, cancellationToken)).FirstOrDefault(p => p.Topic == topic);
        if (wanted == definition.Defaults)
        {
            if (stored is not null) store.RemovePreference(stored); // back to the defaults
        }
        else if (stored is null)
        {
            store.AddPreference(new NotificationPreference(userId, topic, wanted));
        }
        else
        {
            stored.Change(wanted);
        }

        var saved = await store.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;
        return new PreferenceDto(topic, wanted.Channels().ToList(), definition.Defaults.Channels().ToList(), wanted != definition.Defaults, false);
    }
}
