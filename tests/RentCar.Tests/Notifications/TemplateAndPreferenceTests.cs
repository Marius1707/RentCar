using System.Text.RegularExpressions;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Results;
using static RentCar.Tests.Notifications.NotificationsHarness;

namespace RentCar.Tests.Notifications;

public sealed class TemplateTests
{
    private static readonly Dictionary<string, string> AllValues = new()
    {
        ["Name"] = "Ion", ["Booking"] = "0193A1B2", ["Vehicle"] = "Dacia Logan (ABC 123)", ["Company"] = "AutoRent", ["Customer"] = "Ion Popescu",
        ["PickupAt"] = "01.12.2026 10:00", ["ReturnAt"] = "04.12.2026 10:00", ["Total"] = "1500.00", ["Currency"] = "MDL", ["Reason"] = "motiv",
        ["Document"] = "CTR-2026-000001", ["Number"] = "INV-2026-000001", ["InvoiceType"] = "Rental", ["Amount"] = "100.00", ["Captured"] = "0.00",
        ["Count"] = "2", ["HasSevere"] = "true", ["Description"] = "zgârietură", ["Severity"] = "3", ["IsLate"] = "true",
        ["RegistrationNumber"] = "ABC 123", ["DocumentType"] = "RCA", ["DocumentNumber"] = "R-1", ["ExpiresOn"] = "05.12.2026", ["DaysLeft"] = "5",
        ["Expired"] = "false", ["Mandatory"] = "true", ["Mileage"] = "28500", ["Task"] = "Schimb ulei", ["Status"] = "DueSoon", ["KmLeft"] = "800",
        ["DueOn"] = "-", ["DueAtKm"] = "29300", ["Title"] = "Revizie", ["TriggeredBy"] = "km"
    };

    public static TheoryData<string, Audience, string> EveryTemplate()
    {
        var data = new TheoryData<string, Audience, string>();
        foreach (var topic in TopicCatalog.All.Where(t => t.Topic != NotificationTopics.Otp))
        foreach (var language in TemplateCatalog.Languages)
        {
            data.Add(topic.Topic, topic.Audience, language);
        }

        foreach (var topic in new[] { NotificationTopics.BookingCancelled, NotificationTopics.BookingNoShow, NotificationTopics.LateReturn })
        foreach (var language in TemplateCatalog.Languages)
        {
            data.Add(topic, Audience.Staff, language);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryTemplate))]
    public void Every_topic_has_a_template_in_ro_ru_and_en_with_every_placeholder_filled(string topic, Audience audience, string language)
    {
        var rendered = TemplateCatalog.Render(topic, audience, language, AllValues);

        Assert.Equal(language, rendered.Language);
        Assert.False(string.IsNullOrWhiteSpace(rendered.Subject));
        Assert.DoesNotMatch(new Regex(@"\{\{"), rendered.Subject + rendered.Body);
    }

    [Fact]
    public void The_same_message_reads_differently_in_each_language()
    {
        var data = new Dictionary<string, string>(AllValues);

        var ro = TemplateCatalog.Render(NotificationTopics.BookingConfirmed, Audience.Client, "ro", data);
        var ru = TemplateCatalog.Render(NotificationTopics.BookingConfirmed, Audience.Client, "ru", data);
        var en = TemplateCatalog.Render(NotificationTopics.BookingConfirmed, Audience.Client, "en", data);

        Assert.Equal("Rezervarea 0193A1B2 este confirmată", ro.Subject);
        Assert.Equal("Бронирование 0193A1B2 подтверждено", ru.Subject);
        Assert.Equal("Booking 0193A1B2 is confirmed", en.Subject);
        Assert.All(new[] { ro, ru, en }, r => Assert.Contains("Dacia Logan (ABC 123)", r.Body));
    }

    [Fact]
    public void An_unknown_language_falls_back_to_romanian_and_missing_values_become_empty()
    {
        var rendered = TemplateCatalog.Render(NotificationTopics.BookingConfirmed, Audience.Client, "de", new Dictionary<string, string> { ["Booking"] = "X1" });

        Assert.Equal("ro", rendered.Language);
        Assert.Equal("Rezervarea X1 este confirmată", rendered.Subject);
        Assert.DoesNotContain("{{", rendered.Body);
    }

    [Theory]
    [InlineData("ro", "true", "a EXPIRAT — vehiculul nu mai poate fi închiriat")]
    [InlineData("ru", "true", "ИСТЁК — автомобиль нельзя сдавать в аренду")]
    [InlineData("en", "false", "expires in 5 days")]
    public void Language_dependent_wording_is_computed_from_the_event_data(string language, string expired, string expected)
    {
        var data = new Dictionary<string, string>(AllValues) { ["Expired"] = expired };

        Assert.Contains(expected, TemplateCatalog.Render(NotificationTopics.DocumentExpiring, Audience.Staff, language, data).Body);
    }
}

public sealed class PreferenceTests
{
    [Fact]
    public async Task Without_preferences_the_topic_defaults_are_used()
    {
        var h = new NotificationsHarness();

        await h.Dispatcher.DispatchAsync(Event(NotificationTopics.BookingConfirmed), Audience.Client, [Recipient(Client)]);

        Assert.Single(h.InAppChannel.Sent);
        Assert.Single(h.EmailChannel.Sent);
        Assert.Empty(h.SmsChannel.Sent); // not a default channel of this topic
    }

    [Fact]
    public async Task A_user_chooses_the_channels_of_a_topic()
    {
        var h = new NotificationsHarness();
        var set = await h.Preferences.SetAsync(Client.UserId, Audience.Client, NotificationTopics.BookingConfirmed, [NotificationChannel.Sms]);
        Assert.True(set.IsSuccess);

        await h.Dispatcher.DispatchAsync(Event(NotificationTopics.BookingConfirmed), Audience.Client, [Recipient(Client)]);

        Assert.Empty(h.InAppChannel.Sent);
        Assert.Empty(h.EmailChannel.Sent);
        Assert.Equal("+373 69 123456", Assert.Single(h.SmsChannel.Sent).Destination);
    }

    [Fact]
    public async Task A_topic_can_be_switched_off_and_reset_to_its_defaults()
    {
        var h = new NotificationsHarness();
        await h.Preferences.SetAsync(Client.UserId, Audience.Client, NotificationTopics.InvoiceIssued, []);
        await h.Dispatcher.DispatchAsync(Event(NotificationTopics.InvoiceIssued, "e1"), Audience.Client, [Recipient(Client)]);
        Assert.Empty(h.AllChannels.SelectMany(c => c.Sent));

        await h.Preferences.SetAsync(Client.UserId, Audience.Client, NotificationTopics.InvoiceIssued, [NotificationChannel.InApp, NotificationChannel.Email]);

        Assert.Empty(h.Store.Preferences); // the defaults again: nothing stored
        var listed = Assert.Single(await h.Preferences.ListAsync(Client.UserId, Audience.Client), p => p.Topic == NotificationTopics.InvoiceIssued);
        Assert.False(listed.IsCustomized);
    }

    [Theory]
    [InlineData(NotificationTopics.Otp)]
    [InlineData(NotificationTopics.LateReturn)]
    public async Task OTP_and_critical_alerts_cannot_be_switched_off(string topic)
    {
        var h = new NotificationsHarness();

        var result = await h.Preferences.SetAsync(Client.UserId, Audience.Client, topic, []);

        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.True(Assert.Single(await h.Preferences.ListAsync(Client.UserId, Audience.Client), p => p.Topic == topic).Locked);
    }

    [Fact]
    public async Task A_critical_event_ignores_the_stored_preferences()
    {
        var h = new NotificationsHarness();
        h.Store.Preferences.Add(new NotificationPreference(Operator.UserId, NotificationTopics.DocumentExpiring, ChannelSet.None)); // switched off earlier

        await h.Dispatcher.DispatchAsync(Event(NotificationTopics.DocumentExpiring, "rca-expired", critical: true), Audience.Staff, [Recipient(Operator)]);
        await h.Dispatcher.DispatchAsync(Event(NotificationTopics.DocumentExpiring, "casco-30-days"), Audience.Staff, [Recipient(Operator)]);

        Assert.All(h.EmailChannel.Sent, m => Assert.Contains("rca-expired", h.Store.Logs.Single(l => l.Id == m.LogId).IdempotencyKey));
        Assert.Single(h.EmailChannel.Sent);
    }

    [Fact]
    public async Task Staff_and_clients_see_their_own_topics()
    {
        var h = new NotificationsHarness();

        var client = await h.Preferences.ListAsync(Client.UserId, Audience.Client);
        var staff = await h.Preferences.ListAsync(Operator.UserId, Audience.Staff);

        Assert.Contains(client, p => p.Topic == NotificationTopics.PickupReminder24h);
        Assert.DoesNotContain(client, p => p.Topic == NotificationTopics.ServiceDue);
        Assert.Contains(staff, p => p.Topic == NotificationTopics.ServiceDue);
        Assert.Contains(staff, p => p.Topic == NotificationTopics.LateReturn && p.Locked);
        Assert.Equal(ErrorType.NotFound, (await h.Preferences.SetAsync(Client.UserId, Audience.Client, NotificationTopics.ServiceDue, [])).Error.Type);
    }

    private static Modules.Notifications.Application.Observers.Recipient Recipient(UserContact c) => Modules.Notifications.Application.Observers.Recipient.From(c);
}
