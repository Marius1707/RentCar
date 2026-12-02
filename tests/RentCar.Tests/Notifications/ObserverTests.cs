using Microsoft.Extensions.Logging.Abstractions;
using RentCar.Modules.Notifications.Application.Dispatch;
using RentCar.Modules.Notifications.Application.Observers;
using RentCar.Modules.Notifications.Application.Translation;
using RentCar.Modules.Notifications.Domain;
using static RentCar.Tests.Notifications.NotificationsHarness;

namespace RentCar.Tests.Notifications;

public sealed class ObserverTests
{
    /// <summary>Records which observer was asked to dispatch what, to whom.</summary>
    private sealed class RecordingDispatcher : INotificationDispatcher
    {
        public List<(string Topic, Audience Audience, IReadOnlyList<Recipient> Recipients)> Calls { get; } = [];

        public Task<int> DispatchAsync(NotificationEvent e, Audience audience, IReadOnlyList<Recipient> recipients, CancellationToken cancellationToken = default)
        {
            Calls.Add((e.Topic, audience, recipients));
            return Task.FromResult(recipients.Count);
        }
    }

    private sealed class CountingObserver(string name, params string[] topics) : INotificationObserver
    {
        public string Name => name;
        public IReadOnlyCollection<string> Topics => topics;
        public List<string> Received { get; } = [];
        public Func<Task>? OnUpdate { get; set; }
        public void SubscribeTo(INotificationEventPublisher publisher) { foreach (var t in topics) publisher.Subscribe(t, this); }
        public void UnsubscribeFrom(INotificationEventPublisher publisher) { foreach (var t in topics) publisher.Unsubscribe(t, this); }

        public async Task UpdateAsync(NotificationEvent e, CancellationToken cancellationToken = default)
        {
            Received.Add(e.Topic);
            if (OnUpdate is not null) await OnUpdate();
        }
    }

    private static (NotificationEventPublisher Publisher, RecordingDispatcher Dispatcher, NotificationsHarness H) RealObservers()
    {
        var h = new NotificationsHarness();
        var dispatcher = new RecordingDispatcher();
        var publisher = new NotificationEventPublisher(
        [
            new ClientNotificationObserver(dispatcher, h.Users),
            new OperatorNotificationObserver(dispatcher, h.Users, h.Partners),
            new MechanicNotificationObserver(dispatcher, h.Users),
            new AdminNotificationObserver(dispatcher, h.Users)
        ], NullLogger<NotificationEventPublisher>.Instance);
        return (publisher, dispatcher, h);
    }

    public static TheoryData<string, string[]> Subscriptions => new()
    {
        { NotificationTopics.BookingHeld, ["Client"] },
        { NotificationTopics.BookingPaid, ["Client"] },
        { NotificationTopics.BookingConfirmed, ["Client"] },
        { NotificationTopics.BookingRejected, ["Client"] },
        { NotificationTopics.BookingExtended, ["Client"] },
        { NotificationTopics.VehicleReassigned, ["Client"] },
        { NotificationTopics.ContractToSign, ["Client"] },
        { NotificationTopics.InvoiceIssued, ["Client"] },
        { NotificationTopics.DepositReleased, ["Client"] },
        { NotificationTopics.PickupReminder24h, ["Client"] },
        { NotificationTopics.PickupReminder2h, ["Client"] },
        { NotificationTopics.BookingCancelled, ["Client", "Operator"] },
        { NotificationTopics.BookingNoShow, ["Client", "Operator"] },
        { NotificationTopics.LateReturn, ["Client", "Operator"] },
        { NotificationTopics.BookingToConfirm, ["Operator"] },
        { NotificationTopics.DamageCaseEstimated, ["Operator"] },
        { NotificationTopics.WorkOrderClosed, ["Operator"] },
        { NotificationTopics.NewDamage, ["Operator", "Mechanic"] },
        { NotificationTopics.DamageCaseOpened, ["Mechanic"] },
        { NotificationTopics.ServiceDue, ["Mechanic", "Admin"] },
        { NotificationTopics.DocumentExpiring, ["Operator", "Admin"] }
    };

    [Theory]
    [MemberData(nameof(Subscriptions))]
    public void Each_observer_subscribes_only_to_its_own_topics(string topic, string[] observers)
    {
        var (publisher, _, _) = RealObservers();

        Assert.Equal(observers.Order(), publisher.SubscribersOf(topic).Select(o => o.Name).Order());
    }

    [Fact]
    public async Task Each_observer_receives_only_its_events_and_decides_the_recipients()
    {
        var (publisher, dispatcher, _) = RealObservers();

        await publisher.PublishAsync(Event(NotificationTopics.BookingConfirmed));
        await publisher.PublishAsync(Event(NotificationTopics.DamageCaseOpened));
        await publisher.PublishAsync(Event(NotificationTopics.DocumentExpiring));

        Assert.Collection(dispatcher.Calls,
            c => Assert.Equal((NotificationTopics.BookingConfirmed, Audience.Client, Client.Email), (c.Topic, c.Audience, Assert.Single(c.Recipients).Email)),
            c => Assert.Equal((NotificationTopics.DamageCaseOpened, Mechanic.Email), (c.Topic, Assert.Single(c.Recipients).Email)),
            c => Assert.Equal([Operator.Email, "office@autorent.md"], c.Recipients.Select(r => r.Email)), // operators of the company + its contact address
            c => Assert.Equal(Admin.Email, Assert.Single(c.Recipients).Email));
    }

    [Fact]
    public async Task Staff_observers_only_reach_the_company_of_the_event()
    {
        var (publisher, dispatcher, _) = RealObservers();

        await publisher.PublishAsync(Event(NotificationTopics.BookingToConfirm) with { PartnerId = OtherPartnerId });

        Assert.Empty(dispatcher.Calls); // nobody of AutoRent is told about another company's booking
    }

    [Fact]
    public async Task Subscribe_and_unsubscribe_change_who_is_notified_without_changing_the_publisher()
    {
        var first = new CountingObserver("First", NotificationTopics.BookingConfirmed, NotificationTopics.InvoiceIssued);
        var second = new CountingObserver("Second", NotificationTopics.BookingConfirmed);
        var publisher = new NotificationEventPublisher([first, second], NullLogger<NotificationEventPublisher>.Instance); // both from "DI"

        Assert.Equal(2, await publisher.PublishAsync(Event(NotificationTopics.BookingConfirmed)));
        second.UnsubscribeFrom(publisher);
        Assert.Equal(1, await publisher.PublishAsync(Event(NotificationTopics.BookingConfirmed)));
        Assert.Equal(1, await publisher.PublishAsync(Event(NotificationTopics.InvoiceIssued)));
        Assert.Equal(0, await publisher.PublishAsync(Event(NotificationTopics.ServiceDue)));
        publisher.Subscribe(NotificationTopics.ServiceDue, second);
        publisher.Subscribe(NotificationTopics.ServiceDue, second); // subscribing twice does not notify twice
        Assert.Equal(1, await publisher.PublishAsync(Event(NotificationTopics.ServiceDue)));

        Assert.Equal([NotificationTopics.BookingConfirmed, NotificationTopics.BookingConfirmed, NotificationTopics.InvoiceIssued], first.Received);
        Assert.Equal([NotificationTopics.BookingConfirmed, NotificationTopics.ServiceDue], second.Received);
    }

    [Fact]
    public async Task A_failing_observer_does_not_stop_the_others_and_the_event_is_retried()
    {
        var failing = new CountingObserver("Failing", NotificationTopics.BookingConfirmed) { OnUpdate = () => throw new InvalidOperationException("boom") };
        var healthy = new CountingObserver("Healthy", NotificationTopics.BookingConfirmed);
        var publisher = new NotificationEventPublisher([failing, healthy], NullLogger<NotificationEventPublisher>.Instance);

        await Assert.ThrowsAsync<AggregateException>(() => publisher.PublishAsync(Event(NotificationTopics.BookingConfirmed)));

        Assert.Single(healthy.Received);
    }

    [Theory]
    [InlineData("Held", new[] { NotificationTopics.BookingHeld })]
    [InlineData("PendingConfirmation", new[] { NotificationTopics.BookingPaid, NotificationTopics.BookingToConfirm })]
    [InlineData("Rejected", new[] { NotificationTopics.BookingRejected })]
    [InlineData("NoShow", new[] { NotificationTopics.BookingNoShow })]
    [InlineData("Active", new string[0])]
    [InlineData("Completed", new string[0])]
    public void Booking_status_changes_map_to_topics(string status, string[] topics) =>
        Assert.Equal(topics, IntegrationEventTranslator.TopicsForStatus(status));

    [Fact]
    public async Task A_paid_booking_tells_the_client_and_asks_the_operators_to_confirm()
    {
        var h = new NotificationsHarness();

        await h.Translator.HandleAsync(new BookingStatusChangedIntegrationEvent(BookingId, PartnerId, Client.UserId, VehicleId, "Held", "PendingConfirmation", null,
            Now.AddDays(2), Now.AddDays(5), 1500m, "MDL", Now));

        var clientMail = Assert.Single(h.EmailChannel.Sent, m => m.Destination == Client.Email);
        Assert.Equal(NotificationTopics.BookingPaid, clientMail.Topic);
        Assert.Contains("1500.00 MDL", clientMail.Body);
        Assert.Contains("Dacia Logan (ABC 123)", clientMail.Body);
        var operatorMail = Assert.Single(h.EmailChannel.Sent, m => m.Destination == Operator.Email);
        Assert.Equal(NotificationTopics.BookingToConfirm, operatorMail.Topic);
        Assert.StartsWith("Бронирование на подтверждение", operatorMail.Subject); // the operator reads Russian
        Assert.Equal(2, h.InAppChannel.Sent.Count);
        Assert.Contains((PartnerId, NotificationTopics.BookingToConfirm), h.Realtime.ToPartners);
    }
}
