using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Application.Channels;
using RentCar.Shared.Auth;

namespace RentCar.Modules.Notifications.Infrastructure.Realtime;

/// <summary>
/// SignalR hub at <c>/hubs/notifications</c> (token in the <c>access_token</c> query string). Each connection joins
/// <c>user:{id}</c> and, for staff, <c>partner:{id}</c>. Server → client messages: <c>notification</c> (a new in-app
/// notification for this user) and <c>partnerEvent</c> (something happened in the company — refresh the dashboards).
/// </summary>
[Authorize]
public sealed class NotificationsHub : Hub
{
    public const string Path = "/hubs/notifications";

    public static string UserGroup(Guid userId) => $"user:{userId:N}";

    public static string PartnerGroup(Guid partnerId) => $"partner:{partnerId:N}";

    public override async Task OnConnectedAsync()
    {
        // The hub has no HTTP request per message: the validated token of the connection is the source of the user.
        if (Guid.TryParse(Context.User?.FindFirst(RentCarClaimTypes.UserId)?.Value, out var userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        }

        if (Guid.TryParse(Context.User?.FindFirst(RentCarClaimTypes.PartnerId)?.Value, out var partnerId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, PartnerGroup(partnerId));
        }

        await base.OnConnectedAsync();
    }
}

internal sealed class SignalRRealtimeNotifier(IHubContext<NotificationsHub> hub) : IRealtimeNotifier
{
    public Task ToUserAsync(Guid userId, InAppNotificationDto notification, CancellationToken cancellationToken = default) =>
        hub.Clients.Group(NotificationsHub.UserGroup(userId)).SendAsync("notification", notification, cancellationToken);

    public Task ToPartnerAsync(Guid partnerId, string topic, string title, CancellationToken cancellationToken = default) =>
        hub.Clients.Group(NotificationsHub.PartnerGroup(partnerId)).SendAsync("partnerEvent", new { topic, title }, cancellationToken);
}
