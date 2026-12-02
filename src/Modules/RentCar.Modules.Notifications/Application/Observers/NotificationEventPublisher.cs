using Microsoft.Extensions.Logging;

namespace RentCar.Modules.Notifications.Application.Observers;

/// <summary>
/// Something worth telling people, translated from another module's integration event (or raised by a job).
/// <paramref name="EventKey"/> identifies the source event: with the topic, recipient and channel it is the idempotency
/// key of each delivery, so an event delivered twice by an outbox sends nothing the second time.
/// </summary>
internal sealed record NotificationEvent(string Topic, string EventKey, DateTime OccurredOnUtc, IReadOnlyDictionary<string, string> Data)
{
    public Guid? PartnerId { get; init; }

    public Guid? CustomerId { get; init; }

    public Guid? BookingId { get; init; }

    public Guid? VehicleId { get; init; }

    /// <summary>Critical alerts (expired RCA / ITP, overdue service) ignore the user's preferences, like OTP and late returns.</summary>
    public bool IsCritical { get; init; }

    /// <summary>Address to use when there is no user account to notify (e.g. a B2B buyer's invoice e-mail).</summary>
    public string? FallbackEmail { get; init; }
}

/// <summary>A person (or a mailbox without account) a notification goes to.</summary>
internal sealed record Recipient(Guid? UserId, string FullName, string? Email, string? Phone, string Language)
{
    public string Key => UserId?.ToString("N") ?? (Email ?? Phone ?? "?").ToLowerInvariant();

    public static Recipient From(UserContact c) => new(c.UserId, c.FullName, c.Email, c.Phone, c.Language);
}

/// <summary>OBSERVER — the observer interface.</summary>
internal interface INotificationObserver
{
    string Name { get; }

    /// <summary>The topics this observer cares about; it subscribes to exactly these.</summary>
    IReadOnlyCollection<string> Topics { get; }

    void SubscribeTo(INotificationEventPublisher publisher);

    void UnsubscribeFrom(INotificationEventPublisher publisher);

    /// <summary>Called by the subject for each event of a subscribed topic.</summary>
    Task UpdateAsync(NotificationEvent notificationEvent, CancellationToken cancellationToken = default);
}

/// <summary>OBSERVER — the subject.</summary>
internal interface INotificationEventPublisher
{
    void Subscribe(string topic, INotificationObserver observer);

    void Unsubscribe(string topic, INotificationObserver observer);

    IReadOnlyList<INotificationObserver> SubscribersOf(string topic);

    /// <summary>Notifies every observer subscribed to the event's topic; returns how many were notified.</summary>
    Task<int> PublishAsync(NotificationEvent notificationEvent, CancellationToken cancellationToken = default);
}

/// <summary>
/// OBSERVER — concrete subject, fed by the integration events of the other modules (through their outboxes, see
/// <see cref="Translation.IntegrationEventTranslator"/>) and by the reminder jobs. It knows observers only through
/// <see cref="INotificationObserver"/>: the observers come from DI and subscribe themselves, so adding one is a new
/// registration — the publisher does not change. An observer that fails does not stop the others; the failure is
/// rethrown at the end so the outbox delivers the event again (deliveries are idempotent).
/// </summary>
internal sealed class NotificationEventPublisher : INotificationEventPublisher
{
    private readonly Dictionary<string, List<INotificationObserver>> subscriptions = new(StringComparer.Ordinal);
    private readonly ILogger<NotificationEventPublisher> logger;

    public NotificationEventPublisher(IEnumerable<INotificationObserver> observers, ILogger<NotificationEventPublisher> logger)
    {
        this.logger = logger;
        foreach (var observer in observers)
        {
            observer.SubscribeTo(this);
        }
    }

    public void Subscribe(string topic, INotificationObserver observer)
    {
        if (!subscriptions.TryGetValue(topic, out var list)) subscriptions[topic] = list = [];
        if (!list.Contains(observer)) list.Add(observer);
    }

    public void Unsubscribe(string topic, INotificationObserver observer)
    {
        if (subscriptions.TryGetValue(topic, out var list)) list.Remove(observer);
    }

    public IReadOnlyList<INotificationObserver> SubscribersOf(string topic) =>
        subscriptions.TryGetValue(topic, out var list) ? list.ToList() : [];

    public async Task<int> PublishAsync(NotificationEvent notificationEvent, CancellationToken cancellationToken = default)
    {
        var observers = SubscribersOf(notificationEvent.Topic);
        if (observers.Count == 0)
        {
            logger.LogDebug("No observer for {Topic}", notificationEvent.Topic);
            return 0;
        }

        var failures = new List<Exception>();
        foreach (var observer in observers)
        {
            try
            {
                await observer.UpdateAsync(notificationEvent, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Observer {Observer} failed on {Topic} ({EventKey})", observer.Name, notificationEvent.Topic, notificationEvent.EventKey);
                failures.Add(ex);
            }
        }

        if (failures.Count > 0) throw new AggregateException($"{failures.Count} observer(s) failed on {notificationEvent.Topic}.", failures);
        return observers.Count;
    }
}
