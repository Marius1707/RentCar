using Microsoft.Extensions.Logging;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Application.Channels;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Time;

namespace RentCar.Modules.Notifications.Infrastructure.Channels;

/// <summary>ADAPTER — in-app: the notification is stored (read / unread) and pushed in real time over SignalR.</summary>
internal sealed class InAppChannel(INotificationStore store, IRealtimeNotifier realtime, IClock clock, ILogger<InAppChannel> logger) : INotificationChannel
{
    public NotificationChannel Channel => NotificationChannel.InApp;

    public async Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken = default)
    {
        if (message.RecipientUserId is not { } userId) return ChannelResult.Rejected("In-app notifications need a user account.");
        if (await store.InAppExistsForLogAsync(message.LogId, cancellationToken)) return ChannelResult.Ok("in-app:existing");

        var notification = new InAppNotification(message.LogId, userId, message.Topic, message.Subject, message.Body, clock.UtcNow);
        store.AddInApp(notification);
        var saved = await store.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return ChannelResult.Transient(saved.Error.Message);

        try
        {
            await realtime.ToUserAsync(userId, notification.ToDto(), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Real-time push of {NotificationId} failed (it is stored; the client sees it on refresh)", notification.Id);
        }

        return ChannelResult.Ok($"in-app:{notification.Id:N}");
    }
}
