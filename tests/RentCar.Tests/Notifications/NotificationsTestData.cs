using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Application.Channels;
using RentCar.Modules.Notifications.Application.Dispatch;
using RentCar.Modules.Notifications.Application.Jobs;
using RentCar.Modules.Notifications.Application.Observers;
using RentCar.Modules.Notifications.Application.Translation;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Files;
using RentCar.Shared.Results;

namespace RentCar.Tests.Notifications;

internal sealed class InMemoryNotificationStore : INotificationStore
{
    public List<NotificationLog> Logs { get; } = [];
    public List<InAppNotification> InApp { get; } = [];
    public List<NotificationPreference> Preferences { get; } = [];

    public Task<bool> LogExistsAsync(string idempotencyKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(Logs.Any(l => l.IdempotencyKey == idempotencyKey));

    public Task<Result> AddLogAsync(NotificationLog log, CancellationToken cancellationToken = default)
    {
        if (Logs.Any(l => l.IdempotencyKey == log.IdempotencyKey)) return Task.FromResult<Result>(Error.Conflict("Notifications.Duplicate", "duplicate"));
        Logs.Add(log);
        return Task.FromResult(Result.Success());
    }

    public Task<NotificationLog?> GetLogAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(Logs.FirstOrDefault(l => l.Id == id));

    public Task<IReadOnlyList<NotificationLog>> ListDueAsync(DateTime utcNow, int take, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<NotificationLog>>(Logs.Where(l => l.IsDue(utcNow)).OrderBy(l => l.NextAttemptAt).Take(take).ToList());

    public Task<PagedResult<NotificationLog>> SearchLogsAsync(NotificationLogQuery q, CancellationToken cancellationToken = default)
    {
        var found = Logs.Where(l => (q.Status is null || l.Status == q.Status) && (q.Channel is null || l.Channel == q.Channel) && (q.Topic is null || l.Topic == q.Topic)).ToList();
        return Task.FromResult(new PagedResult<NotificationLog>(found.Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToList(), q.Page, q.PageSize, found.Count));
    }

    public Task<bool> InAppExistsForLogAsync(Guid logId, CancellationToken cancellationToken = default) => Task.FromResult(InApp.Any(n => n.LogId == logId));

    public void AddInApp(InAppNotification notification) => InApp.Add(notification);

    public Task<InAppNotification?> GetInAppAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(InApp.FirstOrDefault(n => n.Id == id));

    public Task<PagedResult<InAppNotification>> ListInAppAsync(Guid userId, bool unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var found = InApp.Where(n => n.UserId == userId && (!unreadOnly || !n.IsRead)).OrderByDescending(n => n.PostedAt).ToList();
        return Task.FromResult(new PagedResult<InAppNotification>(found.Skip((page - 1) * pageSize).Take(pageSize).ToList(), page, pageSize, found.Count));
    }

    public Task<int> CountUnreadAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(InApp.Count(n => n.UserId == userId && !n.IsRead));

    public Task<int> MarkAllReadAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var unread = InApp.Where(n => n.UserId == userId && !n.IsRead).ToList();
        unread.ForEach(n => n.MarkRead(utcNow));
        return Task.FromResult(unread.Count);
    }

    public Task<IReadOnlyList<NotificationPreference>> ListPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<NotificationPreference>>(Preferences.Where(p => p.UserId == userId).ToList());

    public void AddPreference(NotificationPreference preference) => Preferences.Add(preference);

    public void RemovePreference(NotificationPreference preference) => Preferences.Remove(preference);

    public Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(Result.Success());
}

/// <summary>A channel that records what it was asked to send; the next results can be scripted.</summary>
internal sealed class RecordingChannel(NotificationChannel channel) : INotificationChannel
{
    public NotificationChannel Channel => channel;

    public List<ChannelMessage> Sent { get; } = [];

    public Queue<Func<ChannelResult>> Next { get; } = new();

    public Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken = default)
    {
        Sent.Add(message);
        return Task.FromResult(Next.TryDequeue(out var next) ? next() : ChannelResult.Ok($"{channel}:{Sent.Count}"));
    }
}

internal sealed class RecordingRealtime : IRealtimeNotifier
{
    public List<(Guid UserId, string Title)> ToUsers { get; } = [];
    public List<(Guid PartnerId, string Topic)> ToPartners { get; } = [];

    public Task ToUserAsync(Guid userId, InAppNotificationDto notification, CancellationToken cancellationToken = default)
    {
        ToUsers.Add((userId, notification.Title));
        return Task.CompletedTask;
    }

    public Task ToPartnerAsync(Guid partnerId, string topic, string title, CancellationToken cancellationToken = default)
    {
        ToPartners.Add((partnerId, topic));
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryFileStorage : IFileStorage
{
    public Dictionary<string, byte[]> Files { get; } = [];

    public Task<StoredFile> SaveAsync(string folder, string fileName, string contentType, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        var key = $"{folder}/{Guid.NewGuid():N}-{fileName}";
        Files[key] = content.ToArray();
        return Task.FromResult(new StoredFile(key, contentType, content.Length, "hash"));
    }

    public Task<byte[]?> ReadAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult(Files.GetValueOrDefault(key));

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        Files.Remove(key);
        return Task.CompletedTask;
    }
}

/// <summary>The Notifications module wired by hand: real publisher, observers, dispatcher, delivery; recording channels.</summary>
internal sealed class NotificationsHarness
{
    public static readonly DateTime Now = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc); // 10:00 in Chisinau
    public static readonly Guid PartnerId = Guid.Parse("0193a1b2-0000-7000-8000-0000000004aa");
    public static readonly Guid OtherPartnerId = Guid.Parse("0193a1b2-0000-7000-8000-0000000004ab");
    public static readonly Guid VehicleId = Guid.Parse("0193a1b2-0000-7000-8000-0000000004bb");
    public static readonly Guid BookingId = Guid.Parse("0193a1b2-0000-7000-8000-0000000004cc");

    public static readonly UserContact Client = new(Guid.Parse("0193a1b2-0000-7000-8000-000000000401"), "Ion Popescu", "ion@example.md", "+373 69 123456", "ro", "Client", null, true);
    public static readonly UserContact Operator = new(Guid.Parse("0193a1b2-0000-7000-8000-000000000402"), "Ana Operator", "ana@autorent.md", null, "ru", "Operator", PartnerId, true);
    public static readonly UserContact Mechanic = new(Guid.Parse("0193a1b2-0000-7000-8000-000000000403"), "Vasile Mecanic", "vasile@autorent.md", null, "ro", "Mechanic", PartnerId, true);
    public static readonly UserContact Admin = new(Guid.Parse("0193a1b2-0000-7000-8000-000000000404"), "Admin RentCar", "admin@rentcar.local", null, "en", "Admin", null, true);

    public NotificationsHarness()
    {
        Time = new TestTimeProvider(Now);
        Clock = TestClocks.Chisinau(Time);
        var options = Options.Create(Options_);

        Users.GetAsync(default).ReturnsForAnyArgs(c => new[] { Client, Operator, Mechanic, Admin }.FirstOrDefault(u => u.UserId == c.Arg<Guid>()));
        Users.ListStaffAsync(default, default!).ReturnsForAnyArgs(c =>
        {
            var partner = c.ArgAt<Guid?>(0);
            var roles = c.ArgAt<IReadOnlyCollection<string>>(1);
            return new[] { Operator, Mechanic, Admin }.Where(u => roles.Contains(u.Role) && (u.Role == "Admin" || u.PartnerId == partner)).ToList();
        });
        Partners.GetPartnerAsync(PartnerId, Arg.Any<CancellationToken>()).Returns(new PartnerInfo(PartnerId, "AutoRent", "1003600000001", "office@autorent.md", "+373 22 000000", true));
        Fleet.GetVehicleAsync(VehicleId, Arg.Any<CancellationToken>()).Returns(new FleetVehicleInfo(
            VehicleId, PartnerId, Guid.NewGuid(), "ABC 123", "Dacia", "Logan", VehicleClass.Economy, 5, true, Mileage: 28_500));

        Delivery = new NotificationDelivery([InAppChannel, EmailChannel, SmsChannel], Store, Files, Clock, options, NullLogger<NotificationDelivery>.Instance);
        Preferences = new PreferenceService(Store);
        Dispatcher = new NotificationDispatcher(Store, Preferences, Delivery, Realtime, Clock, options, NullLogger<NotificationDispatcher>.Instance);
        Sender = new NotificationSender(Store, Delivery, new AttachmentStore(Files), Users, Clock);
        Observers =
        [
            new ClientNotificationObserver(Dispatcher, Users),
            new OperatorNotificationObserver(Dispatcher, Users, Partners),
            new MechanicNotificationObserver(Dispatcher, Users),
            new AdminNotificationObserver(Dispatcher, Users)
        ];
        Publisher = new NotificationEventPublisher(Observers, NullLogger<NotificationEventPublisher>.Instance);
        Context = new NotificationContext(Fleet, Partners, Users, Clock);
        Translator = new IntegrationEventTranslator(Publisher, Context, Bookings);
        Reminders = new ReminderService(Bookings, Publisher, Context, Clock, options);
    }

    public NotificationsOptions Options_ { get; } = new() { Retry = new RetryOptions { MaxAttempts = 4, BaseDelaySeconds = 30, MaxDelayMinutes = 60 } };
    public TestTimeProvider Time { get; }
    public RentCar.Shared.Time.IClock Clock { get; }
    public InMemoryNotificationStore Store { get; } = new();
    public InMemoryFileStorage Files { get; } = new();
    public RecordingChannel InAppChannel { get; } = new(NotificationChannel.InApp);
    public RecordingChannel EmailChannel { get; } = new(NotificationChannel.Email);
    public RecordingChannel SmsChannel { get; } = new(NotificationChannel.Sms);
    public RecordingRealtime Realtime { get; } = new();
    public IUserContactDirectory Users { get; } = Substitute.For<IUserContactDirectory>();
    public IPartnerDirectory Partners { get; } = Substitute.For<IPartnerDirectory>();
    public IFleetDirectory Fleet { get; } = Substitute.For<IFleetDirectory>();
    public IBookingDirectory Bookings { get; } = Substitute.For<IBookingDirectory>();
    public NotificationDelivery Delivery { get; }
    public PreferenceService Preferences { get; }
    public NotificationDispatcher Dispatcher { get; }
    public NotificationSender Sender { get; }
    public IReadOnlyList<INotificationObserver> Observers { get; }
    public NotificationEventPublisher Publisher { get; }
    public NotificationContext Context { get; }
    public IntegrationEventTranslator Translator { get; }
    public ReminderService Reminders { get; }

    public IEnumerable<RecordingChannel> AllChannels => [InAppChannel, EmailChannel, SmsChannel];

    public static NotificationEvent Event(string topic, string key = "evt-1", bool critical = false) =>
        new(topic, key, Now, new Dictionary<string, string> { ["Booking"] = "0193A1B2", ["Vehicle"] = "Dacia Logan (ABC 123)" })
        {
            PartnerId = PartnerId, CustomerId = Client.UserId, BookingId = BookingId, VehicleId = VehicleId, IsCritical = critical
        };

    public static BookingInfo Booking(DateTime pickupAt, DateTime returnAt, string status = "Confirmed") =>
        new(BookingId, PartnerId, Client.UserId, VehicleId, status, pickupAt, returnAt, [], null, null);
}
