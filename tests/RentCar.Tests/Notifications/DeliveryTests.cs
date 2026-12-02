using NSubstitute;
using RentCar.Modules.Notifications.Application.Channels;
using RentCar.Modules.Notifications.Application.Observers;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Results;
using static RentCar.Tests.Notifications.NotificationsHarness;

namespace RentCar.Tests.Notifications;

public sealed class DeliveryTests
{
    private static NotificationMessage Mail(string? key = null, IReadOnlyList<NotificationAttachment>? attachments = null, string topic = NotificationTopics.Direct) =>
        new(NotificationChannel.Email, Client.Email, "Subiect", "Corp", Client.UserId, attachments, topic, key);

    [Fact]
    public async Task Every_delivery_is_logged_with_channel_destination_status_and_attempts()
    {
        var h = new NotificationsHarness();

        Assert.True((await h.Sender.SendAsync(Mail())).IsSuccess);

        var log = Assert.Single(h.Store.Logs);
        Assert.Equal((NotificationChannel.Email, Client.Email, DeliveryStatus.Sent, 1, "Email:1"), (log.Channel, log.Destination, log.Status, log.Attempts, log.ProviderReference));
        Assert.Equal(Now, log.SentAt);
    }

    [Fact]
    public async Task Failures_are_retried_with_exponential_backoff_until_sent()
    {
        var h = new NotificationsHarness();
        h.EmailChannel.Next.Enqueue(() => ChannelResult.Transient("SMTP down"));
        h.EmailChannel.Next.Enqueue(() => throw new IOException("connection reset")); // an exception counts as a transient failure

        Assert.True((await h.Sender.SendAsync(Mail())).IsSuccess); // queued for a retry
        var log = Assert.Single(h.Store.Logs);
        Assert.Equal((DeliveryStatus.Failed, 1, "SMTP down", Now.AddSeconds(30)), (log.Status, log.Attempts, log.LastError, log.NextAttemptAt));

        Assert.Equal(0, await h.Delivery.RetryDueAsync()); // not due yet
        h.Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(1, await h.Delivery.RetryDueAsync());
        Assert.Equal((DeliveryStatus.Failed, 2), (log.Status, log.Attempts));
        Assert.Equal(h.Clock.UtcNow.AddSeconds(60), log.NextAttemptAt); // 30 s × 2

        h.Time.Advance(TimeSpan.FromSeconds(60));
        await h.Delivery.RetryDueAsync();
        Assert.Equal((DeliveryStatus.Sent, 3, null), (log.Status, log.Attempts, log.LastError));
        Assert.Equal(3, h.EmailChannel.Sent.Count);
    }

    [Fact]
    public async Task After_the_last_attempt_the_message_is_abandoned()
    {
        var h = new NotificationsHarness(); // MaxAttempts = 4
        for (var i = 0; i < 4; i++) h.EmailChannel.Next.Enqueue(() => ChannelResult.Transient("down"));

        await h.Sender.SendAsync(Mail());
        for (var i = 0; i < 5; i++)
        {
            h.Time.Advance(TimeSpan.FromHours(1));
            await h.Delivery.RetryDueAsync();
        }

        var log = Assert.Single(h.Store.Logs);
        Assert.Equal((DeliveryStatus.Abandoned, 4, null), (log.Status, log.Attempts, log.NextAttemptAt));
        Assert.Equal(4, h.EmailChannel.Sent.Count);
    }

    [Fact]
    public async Task A_permanent_error_is_not_retried_and_the_caller_is_told()
    {
        var h = new NotificationsHarness();
        h.EmailChannel.Next.Enqueue(() => ChannelResult.Rejected("550 mailbox unavailable"));

        var result = await h.Sender.SendAsync(Mail());

        Assert.Equal("Notifications.NotDelivered", result.Error.Code);
        Assert.Equal((DeliveryStatus.Abandoned, 1), (Assert.Single(h.Store.Logs).Status, h.Store.Logs[0].Attempts));
    }

    [Fact]
    public async Task The_same_idempotency_key_sends_once()
    {
        var h = new NotificationsHarness();

        await h.Sender.SendAsync(Mail("contract-signed:CTR-1"));
        await h.Sender.SendAsync(Mail("contract-signed:CTR-1"));
        await h.Sender.SendAsync(Mail("contract-signed:CTR-2"));

        Assert.Equal(2, h.Store.Logs.Count);
        Assert.Equal(2, h.EmailChannel.Sent.Count);
    }

    [Fact]
    public async Task The_same_event_delivered_twice_by_the_outbox_sends_nothing_the_second_time()
    {
        var h = new NotificationsHarness();
        var confirmed = new BookingStatusChangedIntegrationEvent(BookingId, PartnerId, Client.UserId, VehicleId, "PendingConfirmation", "Confirmed", null,
            Now.AddDays(2), Now.AddDays(5), 1500m, "MDL", Now);

        await h.Translator.HandleAsync(confirmed);
        await h.Translator.HandleAsync(confirmed); // at-least-once delivery

        Assert.Equal(2, h.Store.Logs.Count); // in-app + e-mail, once
        Assert.Single(h.InAppChannel.Sent);
        Assert.Single(h.EmailChannel.Sent);
        Assert.Equal(h.Store.Logs.Count, h.Store.Logs.Select(l => l.IdempotencyKey).Distinct().Count());
    }

    [Fact]
    public async Task Attachments_are_kept_so_a_retry_sends_them_again()
    {
        var h = new NotificationsHarness();
        h.EmailChannel.Next.Enqueue(() => ChannelResult.Transient("down"));
        var pdf = new NotificationAttachment("CTR-2026-000001.pdf", "application/pdf", [0x25, 0x50, 0x44, 0x46]);

        await h.Sender.SendAsync(Mail(attachments: [pdf]));
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Delivery.RetryDueAsync();

        var retried = h.EmailChannel.Sent[^1];
        Assert.Equal(pdf.Content, Assert.Single(retried.Attachments).Content);
        Assert.Equal("CTR-2026-000001.pdf", Assert.Single(h.Store.Logs[0].Attachments).FileName);
    }

    [Fact]
    public async Task One_time_codes_are_not_kept_after_delivery_and_cannot_be_resent()
    {
        var h = new NotificationsHarness();

        await h.Sender.SendAsync(Mail(topic: NotificationTopics.Otp) with { Body = "Codul este 123456" });

        var log = Assert.Single(h.Store.Logs);
        Assert.Contains("123456", h.EmailChannel.Sent[0].Body); // the message itself had it
        Assert.DoesNotContain("123456", log.Body);
        Assert.Equal(ErrorType.Conflict, log.PrepareResend(Now).Error.Type);
    }

    [Fact]
    public async Task An_admin_resend_delivers_the_message_again()
    {
        var h = new NotificationsHarness();
        h.EmailChannel.Next.Enqueue(() => ChannelResult.Rejected("550"));
        await h.Sender.SendAsync(Mail());
        var log = h.Store.Logs[0];
        var api = new Modules.Notifications.Application.NotificationsApi(h.Store, h.Preferences, h.Delivery, h.Reminders, TestCurrentUser.Admin(), h.Clock);

        var resent = await api.ResendAsync(log.Id);

        Assert.Equal((DeliveryStatus.Sent, 2), (resent.Value.Status, resent.Value.Attempts));
        Assert.Equal(ErrorType.Forbidden,
            (await new Modules.Notifications.Application.NotificationsApi(h.Store, h.Preferences, h.Delivery, h.Reminders, TestCurrentUser.Client(), h.Clock).ResendAsync(log.Id)).Error.Type);
    }

    [Fact]
    public async Task Sms_is_skipped_for_a_recipient_without_phone_and_in_app_needs_an_account()
    {
        var h = new NotificationsHarness();
        var mailbox = new Recipient(null, "AutoRent", "office@autorent.md", null, "ro");

        await h.Dispatcher.DispatchAsync(Event(NotificationTopics.LateReturn, "late-1"), Audience.Staff, [Recipient.From(Operator), mailbox]);

        Assert.Equal([Operator.Email, "office@autorent.md"], h.EmailChannel.Sent.Select(m => m.Destination));
        Assert.Equal(Operator.UserId, Assert.Single(h.InAppChannel.Sent).RecipientUserId);
        Assert.Empty(h.SmsChannel.Sent);
    }

    [Fact]
    public async Task Reminders_go_24h_and_2h_before_pickup_and_late_returns_once()
    {
        var h = new NotificationsHarness();
        h.Bookings.ListConfirmedPickingUpAsync(default, default).ReturnsForAnyArgs([NotificationsHarness.Booking(Now.AddHours(20), Now.AddDays(3))]);
        h.Bookings.ListActiveReturningBeforeAsync(default).ReturnsForAnyArgs([NotificationsHarness.Booking(Now.AddHours(-3), Now.AddHours(-1), "Active")]);

        var first = await h.Reminders.RunAsync();
        var again = await h.Reminders.RunAsync();

        Assert.Equal((1, 1), (first.PickupReminders, first.LateReturns));
        Assert.Equal((1, 1), (again.PickupReminders, again.LateReturns)); // found again, but nothing is sent twice
        Assert.Single(h.Store.Logs, l => l.Topic == NotificationTopics.PickupReminder24h && l.Channel == NotificationChannel.Email);
        Assert.Single(h.SmsChannel.Sent, m => m.Topic == NotificationTopics.LateReturn); // client: critical, with SMS
        Assert.Single(h.EmailChannel.Sent, m => m.Topic == NotificationTopics.LateReturn && m.Destination == Operator.Email);

        h.Bookings.ListConfirmedPickingUpAsync(default, default).ReturnsForAnyArgs([NotificationsHarness.Booking(Now.AddHours(20), Now.AddDays(3))]);
        h.Time.Advance(TimeSpan.FromHours(19)); // 1 h before pickup
        await h.Reminders.RunAsync();
        Assert.Single(h.SmsChannel.Sent, m => m.Topic == NotificationTopics.PickupReminder2h);
    }

    [Fact]
    public async Task In_app_notifications_are_listed_and_marked_read()
    {
        var h = new NotificationsHarness();
        h.Store.InApp.Add(new InAppNotification(Guid.NewGuid(), Client.UserId, NotificationTopics.BookingConfirmed, "A", "a", Now));
        h.Store.InApp.Add(new InAppNotification(Guid.NewGuid(), Client.UserId, NotificationTopics.InvoiceIssued, "B", "b", Now.AddMinutes(1)));
        h.Store.InApp.Add(new InAppNotification(Guid.NewGuid(), Operator.UserId, NotificationTopics.BookingToConfirm, "C", "c", Now));
        var api = new Modules.Notifications.Application.NotificationsApi(h.Store, h.Preferences, h.Delivery, h.Reminders, new TestCurrentUser(Shared.Auth.UserRole.Client, null, Client.UserId), h.Clock);

        var page = (await api.ListMineAsync(unreadOnly: true, 1, 10)).Value;
        Assert.Equal(["B", "A"], page.Items.Select(n => n.Title));
        await api.MarkAsync(page.Items[0].Id, read: true);
        Assert.Equal(1, (await api.CountUnreadAsync()).Value.Unread);
        Assert.Equal(ErrorType.NotFound, (await api.MarkAsync(h.Store.InApp[2].Id, read: true)).Error.Type); // another user's notification
        await api.MarkAsync(page.Items[0].Id, read: false);
        Assert.Equal(0, (await api.MarkAllReadAsync()).Value.Unread);
    }
}
