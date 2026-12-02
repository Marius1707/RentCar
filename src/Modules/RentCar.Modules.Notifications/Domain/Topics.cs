namespace RentCar.Modules.Notifications.Domain;

[Flags]
public enum ChannelSet
{
    None = 0,
    InApp = 1,
    Email = 2,
    Sms = 4
}

/// <summary>Who a template is written for.</summary>
public enum Audience
{
    Client,
    Staff
}

/// <param name="IsCritical">Cannot be switched off by the user (OTP, late return): the default channels are always used.</param>
public sealed record TopicDefinition(string Topic, Audience Audience, ChannelSet Defaults, bool IsCritical = false);

public static class ChannelSets
{
    public static ChannelSet Of(NotificationChannel channel) => channel switch
    {
        NotificationChannel.InApp => ChannelSet.InApp,
        NotificationChannel.Email => ChannelSet.Email,
        NotificationChannel.Sms => ChannelSet.Sms,
        _ => ChannelSet.None
    };

    public static IEnumerable<NotificationChannel> Channels(this ChannelSet set) =>
        new[] { NotificationChannel.InApp, NotificationChannel.Email, NotificationChannel.Sms }.Where(c => set.HasFlag(Of(c)));

    public static ChannelSet From(IEnumerable<NotificationChannel> channels) => channels.Aggregate(ChannelSet.None, (all, c) => all | Of(c));
}

/// <summary>Every kind of notification, its audience, default channels and whether it may be switched off.</summary>
public static class TopicCatalog
{
    private const ChannelSet InAppEmail = ChannelSet.InApp | ChannelSet.Email;

    public static readonly IReadOnlyList<TopicDefinition> All =
    [
        new(NotificationTopics.Otp, Audience.Client, ChannelSet.Email | ChannelSet.Sms, IsCritical: true),
        new(NotificationTopics.BookingHeld, Audience.Client, ChannelSet.InApp),
        new(NotificationTopics.BookingPaid, Audience.Client, InAppEmail),
        new(NotificationTopics.BookingConfirmed, Audience.Client, InAppEmail),
        new(NotificationTopics.BookingRejected, Audience.Client, InAppEmail),
        new(NotificationTopics.BookingCancelled, Audience.Client, InAppEmail),
        new(NotificationTopics.BookingNoShow, Audience.Client, InAppEmail),
        new(NotificationTopics.BookingExpired, Audience.Client, ChannelSet.InApp),
        new(NotificationTopics.BookingExtended, Audience.Client, InAppEmail),
        new(NotificationTopics.VehicleReassigned, Audience.Client, InAppEmail | ChannelSet.Sms),
        new(NotificationTopics.ContractToSign, Audience.Client, InAppEmail),
        new(NotificationTopics.InvoiceIssued, Audience.Client, InAppEmail),
        new(NotificationTopics.DepositReleased, Audience.Client, InAppEmail),
        new(NotificationTopics.PickupReminder24h, Audience.Client, InAppEmail),
        new(NotificationTopics.PickupReminder2h, Audience.Client, ChannelSet.InApp | ChannelSet.Sms),
        new(NotificationTopics.LateReturn, Audience.Client, InAppEmail | ChannelSet.Sms, IsCritical: true),

        new(NotificationTopics.BookingToConfirm, Audience.Staff, InAppEmail),
        new(NotificationTopics.NewDamage, Audience.Staff, InAppEmail),
        new(NotificationTopics.DamageCaseOpened, Audience.Staff, InAppEmail),
        new(NotificationTopics.DamageCaseEstimated, Audience.Staff, InAppEmail),
        new(NotificationTopics.DocumentExpiring, Audience.Staff, InAppEmail),
        new(NotificationTopics.ServiceDue, Audience.Staff, InAppEmail),
        new(NotificationTopics.WorkOrderClosed, Audience.Staff, ChannelSet.InApp)
    ];

    /// <summary>A topic has one definition per audience (e.g. a cancellation is told to the client and to the operators).</summary>
    public static TopicDefinition? Find(string topic, Audience audience) =>
        All.FirstOrDefault(t => t.Topic == topic && t.Audience == audience)
        ?? (audience == Audience.Staff && StaffAlso.Contains(topic) ? new TopicDefinition(topic, Audience.Staff, InAppEmail, IsCritical: topic == NotificationTopics.LateReturn) : null);

    public static bool IsCritical(string topic) => All.Any(t => t.Topic == topic && t.IsCritical);

    /// <summary>Client topics also told to the staff (same preferences key, staff template).</summary>
    private static readonly string[] StaffAlso = [NotificationTopics.BookingCancelled, NotificationTopics.BookingNoShow, NotificationTopics.LateReturn];
}
