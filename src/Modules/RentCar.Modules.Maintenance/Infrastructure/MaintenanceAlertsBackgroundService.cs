using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Maintenance.Application;
using RentCar.Shared.Jobs;

namespace RentCar.Modules.Maintenance.Infrastructure;

/// <summary>Runs the maintenance alert job every <c>Maintenance:AlertsIntervalHours</c> (default daily); it only sends what was not sent yet.</summary>
internal sealed class MaintenanceAlertsBackgroundService(
    IServiceScopeFactory scopes,
    IOptions<MaintenanceOptions> options,
    IJobMonitor jobs,
    ILogger<MaintenanceAlertsBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the application (and the outbox processors) start first.
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<AlertService>().RunAsync(stoppingToken);
                if (result.IsFailure) logger.LogWarning("Maintenance alert run failed: {Error}", result.Error.Message);
                jobs.Beat("maintenance:alerts", TimeSpan.FromHours(Math.Max(0.1, options.Value.AlertsIntervalHours)), result.IsFailure ? result.Error.Message : null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                jobs.Beat("maintenance:alerts", TimeSpan.FromHours(Math.Max(0.1, options.Value.AlertsIntervalHours)), ex.Message);
                logger.LogError(ex, "Maintenance alert run failed.");
            }

            await Task.Delay(TimeSpan.FromHours(Math.Max(0.1, options.Value.AlertsIntervalHours)), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
        }
    }
}
