using RentCar.Modules.Notifications.Application.Dispatch;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Auth;

namespace RentCar.Modules.Notifications.Application.Observers;

/// <summary>
/// OBSERVER — base of the concrete observers: subscribes to its own topics, decides the recipients, and hands the
/// event to the dispatcher (templates, preferences, channels, log).
/// </summary>
internal abstract class NotificationObserver(INotificationDispatcher dispatcher) : INotificationObserver
{
    public abstract string Name { get; }

    public abstract IReadOnlyCollection<string> Topics { get; }

    protected abstract Audience Audience { get; }

    public void SubscribeTo(INotificationEventPublisher publisher)
    {
        foreach (var topic in Topics) publisher.Subscribe(topic, this);
    }

    public void UnsubscribeFrom(INotificationEventPublisher publisher)
    {
        foreach (var topic in Topics) publisher.Unsubscribe(topic, this);
    }

    public async Task UpdateAsync(NotificationEvent notificationEvent, CancellationToken cancellationToken = default)
    {
        var recipients = await RecipientsAsync(notificationEvent, cancellationToken);
        if (recipients.Count > 0)
        {
            await dispatcher.DispatchAsync(notificationEvent, Audience, recipients, cancellationToken);
        }
    }

    protected abstract Task<IReadOnlyList<Recipient>> RecipientsAsync(NotificationEvent e, CancellationToken cancellationToken);

    protected static async Task<IReadOnlyList<Recipient>> StaffAsync(IUserContactDirectory users, Guid? partnerId, string role, CancellationToken cancellationToken)
    {
        if (partnerId is null && role != nameof(UserRole.Admin)) return [];
        return (await users.ListStaffAsync(partnerId, [role], cancellationToken)).Where(u => u.IsActive).Select(Recipient.From).ToList();
    }
}

/// <summary>The client of the booking: its life cycle, documents to sign, invoices, deposit, reminders, late return.</summary>
internal sealed class ClientNotificationObserver(INotificationDispatcher dispatcher, IUserContactDirectory users) : NotificationObserver(dispatcher)
{
    public override string Name => "Client";

    public override IReadOnlyCollection<string> Topics { get; } =
    [
        NotificationTopics.BookingHeld, NotificationTopics.BookingPaid, NotificationTopics.BookingConfirmed, NotificationTopics.BookingRejected,
        NotificationTopics.BookingCancelled, NotificationTopics.BookingNoShow, NotificationTopics.BookingExpired, NotificationTopics.BookingExtended,
        NotificationTopics.VehicleReassigned, NotificationTopics.ContractToSign, NotificationTopics.InvoiceIssued, NotificationTopics.DepositReleased,
        NotificationTopics.PickupReminder24h, NotificationTopics.PickupReminder2h, NotificationTopics.LateReturn
    ];

    protected override Audience Audience => Audience.Client;

    protected override async Task<IReadOnlyList<Recipient>> RecipientsAsync(NotificationEvent e, CancellationToken cancellationToken)
    {
        if (e.CustomerId is { } customerId && await users.GetAsync(customerId, cancellationToken) is { IsActive: true } client)
        {
            return [Recipient.From(client)];
        }

        // No account (a B2B buyer): only the e-mail address of the document
        return e.CustomerId is null && !string.IsNullOrWhiteSpace(e.FallbackEmail) ? [new Recipient(null, string.Empty, e.FallbackEmail, null, "ro")] : [];
    }
}

/// <summary>The operators of the company (PartnerId): bookings to confirm, cancellations, late returns, damages, documents, closed work orders.</summary>
internal sealed class OperatorNotificationObserver(INotificationDispatcher dispatcher, IUserContactDirectory users, IPartnerDirectory partners)
    : NotificationObserver(dispatcher)
{
    public override string Name => "Operator";

    public override IReadOnlyCollection<string> Topics { get; } =
    [
        NotificationTopics.BookingToConfirm, NotificationTopics.BookingCancelled, NotificationTopics.BookingNoShow, NotificationTopics.LateReturn,
        NotificationTopics.NewDamage, NotificationTopics.DamageCaseEstimated, NotificationTopics.DocumentExpiring, NotificationTopics.WorkOrderClosed
    ];

    protected override Audience Audience => Audience.Staff;

    protected override async Task<IReadOnlyList<Recipient>> RecipientsAsync(NotificationEvent e, CancellationToken cancellationToken)
    {
        var recipients = (await StaffAsync(users, e.PartnerId, nameof(UserRole.Operator), cancellationToken)).ToList();

        // Vehicle documents also go to the company's contact address (spec §8)
        if (e.Topic == NotificationTopics.DocumentExpiring && e.PartnerId is { } partnerId
            && await partners.GetPartnerAsync(partnerId, cancellationToken) is { } company && !string.IsNullOrWhiteSpace(company.ContactEmail))
        {
            recipients.Add(new Recipient(null, company.Name, company.ContactEmail, null, "ro"));
        }

        return recipients;
    }
}

/// <summary>The mechanics of the company: damages to estimate, services due.</summary>
internal sealed class MechanicNotificationObserver(INotificationDispatcher dispatcher, IUserContactDirectory users) : NotificationObserver(dispatcher)
{
    public override string Name => "Mechanic";

    public override IReadOnlyCollection<string> Topics { get; } = [NotificationTopics.NewDamage, NotificationTopics.DamageCaseOpened, NotificationTopics.ServiceDue];

    protected override Audience Audience => Audience.Staff;

    protected override Task<IReadOnlyList<Recipient>> RecipientsAsync(NotificationEvent e, CancellationToken cancellationToken) =>
        StaffAsync(users, e.PartnerId, nameof(UserRole.Mechanic), cancellationToken);
}

/// <summary>The platform administrators: fleet-wide alerts (documents, services).</summary>
internal sealed class AdminNotificationObserver(INotificationDispatcher dispatcher, IUserContactDirectory users) : NotificationObserver(dispatcher)
{
    public override string Name => "Admin";

    public override IReadOnlyCollection<string> Topics { get; } = [NotificationTopics.DocumentExpiring, NotificationTopics.ServiceDue];

    protected override Audience Audience => Audience.Staff;

    protected override Task<IReadOnlyList<Recipient>> RecipientsAsync(NotificationEvent e, CancellationToken cancellationToken) =>
        StaffAsync(users, null, nameof(UserRole.Admin), cancellationToken);
}
