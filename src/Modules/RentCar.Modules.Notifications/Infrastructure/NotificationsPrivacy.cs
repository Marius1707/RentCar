using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Notifications.Infrastructure.Persistence;
using RentCar.Shared.Events;

namespace RentCar.Modules.Notifications.Infrastructure;

/// <summary>Notifications' part of a client's data export: messages sent to him (OTP bodies are never kept), in-app inbox, preferences.</summary>
internal sealed class NotificationsPersonalDataExporter(NotificationsDbContext db) : IPersonalDataExporter
{
    public string Section => "notifications";

    public async Task<object?> ExportAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        var log = await db.Logs.AsNoTracking().Where(l => l.RecipientUserId == customerId).OrderBy(l => l.QueuedAt).ToListAsync(cancellationToken);
        var inApp = await db.InApp.AsNoTracking().Where(n => n.UserId == customerId).OrderBy(n => n.PostedAt).ToListAsync(cancellationToken);
        var preferences = await db.Preferences.AsNoTracking().Where(p => p.UserId == customerId).ToListAsync(cancellationToken);
        if (log.Count + inApp.Count + preferences.Count == 0) return null;

        return new
        {
            messages = log.Select(l => new { l.Topic, channel = l.Channel.ToString(), l.Destination, l.Subject, body = l.BodyErased ? null : l.Body, status = l.Status.ToString(), l.QueuedAt, l.SentAt }),
            inApp = inApp.Select(n => new { n.Topic, n.Title, n.Body, n.PostedAt, n.ReadAt }),
            preferences = preferences.Select(p => new { p.Topic, channels = p.Channels.ToString() })
        };
    }
}

/// <summary>Erasure of a client (Identity's outbox): inbox and preferences deleted, the delivery log stripped of address and content.</summary>
internal sealed class CustomerErasedNotificationsHandler(NotificationsDbContext db) : IDomainEventHandler<CustomerErasedIntegrationEvent>
{
    public async Task HandleAsync(CustomerErasedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        await db.InApp.Where(n => n.UserId == e.CustomerId).ExecuteDeleteAsync(cancellationToken);
        await db.Preferences.Where(p => p.UserId == e.CustomerId).ExecuteDeleteAsync(cancellationToken);
        var log = await db.Logs.Where(l => l.RecipientUserId == e.CustomerId).ToListAsync(cancellationToken);
        if (log.Count(l => l.ForgetRecipient()) > 0) await db.SaveChangesAsync(cancellationToken);
    }
}
