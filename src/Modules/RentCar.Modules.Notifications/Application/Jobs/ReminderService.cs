using Microsoft.Extensions.Options;
using RentCar.Modules.Notifications.Application.Observers;
using RentCar.Modules.Notifications.Application.Translation;
using RentCar.Shared.Time;

namespace RentCar.Modules.Notifications.Application.Jobs;

public sealed record ReminderRunResult(int PickupReminders, int LateReturns);

/// <summary>
/// The scheduled reminders: confirmed bookings picked up within 24 h (reminder "tomorrow") or 2 h ("soon"), and active
/// rentals not returned <c>Notifications:Jobs:LateReturnGraceMinutes</c> after their return time (client + operators).
/// The event keys include the pickup / return time, so each reminder goes once — and again if the booking is moved.
/// </summary>
internal sealed class ReminderService(
    IBookingDirectory bookings,
    INotificationEventPublisher publisher,
    NotificationContext context,
    IClock clock,
    IOptions<NotificationsOptions> options)
{
    public async Task<ReminderRunResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var pickups = 0;
        foreach (var booking in await bookings.ListConfirmedPickingUpAsync(now, now.AddHours(24), cancellationToken))
        {
            var (topic, tag) = booking.PickupAt <= now.AddHours(2) ? (NotificationTopics.PickupReminder2h, "2h") : (NotificationTopics.PickupReminder24h, "24h");
            await PublishAsync(booking, topic, $"reminder-{tag}:{booking.BookingId:N}:{booking.PickupAt.Ticks}", critical: false, now, cancellationToken);
            pickups++;
        }

        var late = 0;
        var grace = TimeSpan.FromMinutes(Math.Max(0, options.Value.Jobs.LateReturnGraceMinutes));
        foreach (var booking in await bookings.ListActiveReturningBeforeAsync(now - grace, cancellationToken))
        {
            await PublishAsync(booking, NotificationTopics.LateReturn, $"late:{booking.BookingId:N}:{booking.ReturnAt.Ticks}", critical: true, now, cancellationToken);
            late++;
        }

        return new ReminderRunResult(pickups, late);
    }

    private async Task PublishAsync(BookingInfo booking, string topic, string key, bool critical, DateTime now, CancellationToken cancellationToken)
    {
        var data = await context.BookingDataAsync(booking.BookingId, booking.PartnerId, booking.CustomerId, booking.VehicleId, booking.PickupAt, booking.ReturnAt, cancellationToken);
        await publisher.PublishAsync(new NotificationEvent(topic, key, now, data)
        {
            PartnerId = booking.PartnerId, CustomerId = booking.CustomerId, BookingId = booking.BookingId, VehicleId = booking.VehicleId, IsCritical = critical
        }, cancellationToken);
    }
}
