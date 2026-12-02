using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RentCar.Modules.Payments.Application.Invoicing;
using RentCar.Shared.Time;
using RentCar.Shared.Jobs;

namespace RentCar.Modules.Payments.Infrastructure;

/// <summary>
/// Job: every <c>Payments:MonthlyInvoicingIntervalHours</c> (default 6 h) issues the B2B invoices of the previous
/// local (Chisinau) month. Issuing is idempotent, so repeated runs only catch up what is missing.
/// </summary>
internal sealed class MonthlyB2BInvoicingBackgroundService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IJobMonitor jobs,
    ILogger<MonthlyB2BInvoicingBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromHours(configuration.GetValue("Payments:MonthlyInvoicingIntervalHours", 6.0));
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var previous = scope.ServiceProvider.GetRequiredService<IClock>().Today.AddMonths(-1);
                var issued = await scope.ServiceProvider.GetRequiredService<InvoiceIssuer>().IssueMonthlyB2BAsync(previous.Year, previous.Month, stoppingToken);
                if (issued > 0) logger.LogInformation("Issued {Count} monthly B2B invoice(s) for {Month:MM.yyyy}.", issued, previous);
                jobs.Beat("payments:monthly-b2b-invoicing", interval);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                jobs.Beat("payments:monthly-b2b-invoicing", interval, ex.Message);
                logger.LogError(ex, "Monthly B2B invoicing failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
