using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Identity.Application;
using RentCar.Shared.Jobs;

namespace RentCar.Modules.Identity.Infrastructure;

/// <summary>Deletes expired identity document photos every <c>Identity:Privacy:RetentionJobIntervalHours</c> (daily).</summary>
internal sealed class DocumentRetentionBackgroundService(
    IServiceScopeFactory scopes,
    IOptions<IdentityPrivacyOptions> options,
    IJobMonitor jobs,
    ILogger<DocumentRetentionBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromHours(Math.Max(0.1, options.Value.RetentionJobIntervalHours));
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<DocumentRetentionService>().RunAsync(stoppingToken);
                jobs.Beat("identity:document-retention", interval);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                jobs.Beat("identity:document-retention", interval, ex.Message);
                logger.LogError(ex, "Document retention run failed.");
            }

            await Task.Delay(interval, stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
        }
    }
}
