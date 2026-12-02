using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Application.Dispatch;
using RentCar.Modules.Notifications.Application.Jobs;
using RentCar.Shared.Jobs;

namespace RentCar.Modules.Notifications.Infrastructure;

/// <summary>Retries failed deliveries whose next attempt is due (every <c>Notifications:Retry:PollSeconds</c>).</summary>
internal sealed class NotificationRetryBackgroundService(
    IServiceScopeFactory scopes,
    IOptions<NotificationsOptions> options,
    IJobMonitor jobs,
    ILogger<NotificationRetryBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.Value.Retry.PollSeconds)), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
            if (stoppingToken.IsCancellationRequested) break;
            try
            {
                using var scope = scopes.CreateScope();
                var retried = await scope.ServiceProvider.GetRequiredService<NotificationDelivery>().RetryDueAsync(stoppingToken);
                if (retried > 0) logger.LogInformation("Retried {Count} notification(s)", retried);
                jobs.Beat("notifications:retry", TimeSpan.FromSeconds(Math.Max(1, options.Value.Retry.PollSeconds)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                jobs.Beat("notifications:retry", TimeSpan.FromSeconds(Math.Max(1, options.Value.Retry.PollSeconds)), ex.Message);
                logger.LogError(ex, "Notification retry run failed.");
            }
        }
    }
}

/// <summary>Pickup reminders (24 h / 2 h) and late-return alerts, every <c>Notifications:Jobs:IntervalMinutes</c>.</summary>
internal sealed class NotificationJobsBackgroundService(
    IServiceScopeFactory scopes,
    IOptions<NotificationsOptions> options,
    IJobMonitor jobs,
    ILogger<NotificationJobsBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var run = await scope.ServiceProvider.GetRequiredService<ReminderService>().RunAsync(stoppingToken);
                if (run.PickupReminders + run.LateReturns > 0) logger.LogInformation("Reminders: {Pickups} pickup, {Late} late return", run.PickupReminders, run.LateReturns);
                jobs.Beat("notifications:reminders", TimeSpan.FromMinutes(Math.Max(1, options.Value.Jobs.IntervalMinutes)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                jobs.Beat("notifications:reminders", TimeSpan.FromMinutes(Math.Max(1, options.Value.Jobs.IntervalMinutes)), ex.Message);
                logger.LogError(ex, "Notification jobs run failed.");
            }

            await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, options.Value.Jobs.IntervalMinutes)), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
        }
    }
}
