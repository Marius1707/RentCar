using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RentCar.Modules.Bookings.Application;
using RentCar.Shared.Jobs;

namespace RentCar.Modules.Bookings.Infrastructure;

/// <summary>
/// Background job: every <c>Booking:HoldExpirationIntervalSeconds</c> (default 30 s) expires unpaid holds
/// older than 15 minutes, so the vehicle becomes bookable again. Each run uses its own DI scope.
/// </summary>
internal sealed class HoldExpirationBackgroundService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IJobMonitor jobs,
    ILogger<HoldExpirationBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(configuration.GetValue("Booking:HoldExpirationIntervalSeconds", 30));
        using var timer = new PeriodicTimer(interval);

        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<HoldExpirationService>().ExpireDueHoldsAsync(stoppingToken);
                jobs.Beat("booking:hold-expiration", interval);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                jobs.Beat("booking:hold-expiration", interval, ex.Message);
                logger.LogError(ex, "Hold expiration run failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
