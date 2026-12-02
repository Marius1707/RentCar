using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Reporting.Application;
using RentCar.Modules.Reporting.Application.Projections;
using RentCar.Shared.Jobs;

namespace RentCar.Modules.Reporting.Infrastructure;

/// <summary>
/// Weekly report job: checks every <c>Reporting:Weekly:CheckIntervalMinutes</c> whether last week's report is due
/// (Monday from 07:00 local time by default) and not sent yet.
/// Also, once at start-up, rebuilds an empty read model from the other modules' data (first run on an existing database).
/// </summary>
internal sealed class ReportingBackgroundService(
    IServiceScopeFactory scopes,
    IOptions<ReportingOptions> options,
    IJobMonitor jobs,
    ILogger<ReportingBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the application (migrations, outbox processors) start first.
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);

        if (options.Value.RebuildOnStartupWhenEmpty) await RunAsync(RebuildIfEmptyAsync, "initial rebuild", stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var ok = await RunAsync(async (sp, ct) => await sp.GetRequiredService<WeeklyReportService>().RunIfDueAsync(ct), "weekly report", stoppingToken);
            jobs.Beat("reporting:weekly-report", TimeSpan.FromMinutes(Math.Max(1, options.Value.Weekly.CheckIntervalMinutes)), ok ? null : "failed (see the log)");
            await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, options.Value.Weekly.CheckIntervalMinutes)), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    private static async Task RebuildIfEmptyAsync(IServiceProvider sp, CancellationToken ct)
    {
        var store = sp.GetRequiredService<IReportingStore>();
        var empty = (await store.ToListAsync(store.Vehicles.Select(v => v.Id).Take(1), ct)).Count == 0 &&
                    (await store.ToListAsync(store.Bookings.Select(b => b.Id).Take(1), ct)).Count == 0;
        if (!empty) return;

        var fleet = await sp.GetRequiredService<IFleetDirectory>().ListAllVehiclesAsync(ct);
        if (fleet.Count == 0) return;

        await sp.GetRequiredService<ProjectionRebuilder>().RebuildAsync(ct);
    }

    private async Task<bool> RunAsync(Func<IServiceProvider, CancellationToken, Task> work, string name, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await work(scope.ServiceProvider, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Reporting {Job} failed.", name);
            return false;
        }
    }
}
