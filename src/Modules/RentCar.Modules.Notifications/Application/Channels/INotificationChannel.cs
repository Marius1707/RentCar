namespace RentCar.Modules.Notifications.Application.Channels;

/// <summary>What a channel gets to deliver: the rendered message and its attachments.</summary>
internal sealed record ChannelMessage(
    Guid LogId,
    string Topic,
    NotificationChannel Channel,
    Guid? RecipientUserId,
    string Destination,
    string Subject,
    string Body,
    string Language,
    IReadOnlyList<NotificationAttachment> Attachments);

/// <param name="Permanent">Retrying will not help (invalid address / number, rejected by the provider).</param>
internal sealed record ChannelResult(bool Succeeded, string? ProviderReference = null, string? Error = null, bool Permanent = false)
{
    public static ChannelResult Ok(string? providerReference = null) => new(true, providerReference);

    public static ChannelResult Transient(string error) => new(false, Error: error);

    public static ChannelResult Rejected(string error) => new(false, Error: error, Permanent: true);
}

/// <summary>
/// ADAPTER — target interface. Every way of reaching a person (in-app + SignalR, e-mail over SMTP / MailKit, SMS through
/// one of the providers) is adapted to this one interface; the delivery code only knows it.
/// </summary>
internal interface INotificationChannel
{
    NotificationChannel Channel { get; }

    Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken = default);
}

/// <summary>Real-time push to the connected clients (SignalR hub, groups per user and per company).</summary>
internal interface IRealtimeNotifier
{
    Task ToUserAsync(Guid userId, InAppNotificationDto notification, CancellationToken cancellationToken = default);

    Task ToPartnerAsync(Guid partnerId, string topic, string title, CancellationToken cancellationToken = default);
}
