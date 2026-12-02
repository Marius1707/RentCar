using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RentCar.Api.Platform;
using RentCar.Shared.Auth;
using RentCar.Shared.Contracts;
using RentCar.Shared.Outbox;
using RentCar.Shared.Results;

namespace RentCar.Api.Seeding;

/// <summary>
/// <c>dotnet run --project src/RentCar.Api -- seed</c> (Development only): demo data produced by the REAL application services, as a
/// three-month simulation. The seed process swaps three services before the modules register theirs:
/// <list type="bullet">
///   <item>the clock (<see cref="SeedClock"/>): every module reads "now" from it, so a booking made "60 days ago" is validated,
///         priced, invoiced and reported as on that day;</item>
///   <item>the current user (<see cref="SeedCurrentUser"/>): each step runs as the client, operator, mechanic or admin who would do it,
///         through the same multi-tenant proxies as the API;</item>
///   <item>direct messages (<see cref="CapturingNotificationSender"/>): OTP codes and contract e-mails are kept in memory (the seed
///         reads the codes from there); the event notifications go through Notifications as usual.</item>
/// </list>
/// The background services do not run; the outboxes are drained after every step, so the modules react in order.
/// </summary>
internal static class DemoSeedHost
{
    public static bool IsRequested(string[] args) => args.Contains("seed", StringComparer.OrdinalIgnoreCase);

    /// <summary>Before the shared kernel and the modules (their registrations use TryAdd for the clock and the user).</summary>
    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        var clock = new SeedClock(DateTimeOffset.UtcNow);
        services.AddSingleton(clock);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<SeedCurrentUser>();
        services.AddSingleton<ICurrentUser>(sp => sp.GetRequiredService<SeedCurrentUser>());
        services.AddSingleton<CapturedMessages>();

        // Thousands of SQL statements: keep the console readable.
        configuration["Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore"] = "Warning";
        configuration["Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore.Database.Command"] = "Warning";
        configuration["Reporting:RebuildOnStartupWhenEmpty"] = "false";
        // The notifications of three months of history go to their own folders (App_Data, ignored by git), not among the
        // e-mails / SMS the e2e scripts read.
        configuration["Notifications:Email:PickupDirectory"] = "App_Data/mail-demo";
        configuration["Notifications:Sms:OutboxDirectory"] = "App_Data/sms-demo";
    }

    /// <summary>After the modules: direct messages are captured instead of sent.</summary>
    public static void ReplaceNotificationSender(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Scoped<INotificationSender, CapturingNotificationSender>());

    public static async Task<int> RunAsync(WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.Logger.LogError("The demo seed runs only in Development (ASPNETCORE_ENVIRONMENT=Development).");
            return 1;
        }

        await ModuleDatabases.MigrateAsync(app.Services, app.Logger);
        var seeder = new DemoSeeder(
            app.Services,
            app.Services.GetRequiredService<SeedClock>(),
            app.Services.GetRequiredService<SeedCurrentUser>(),
            app.Services.GetRequiredService<CapturedMessages>(),
            app.Services.GetRequiredService<IOutboxDrainer>(),
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Seed"));
        return await seeder.RunAsync() ? 0 : 1;
    }
}

/// <summary>A clock the seed moves forward, step by step, through the simulated three months.</summary>
internal sealed class SeedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Who performs the current step (null = a background job / an outbox handler).</summary>
internal sealed record SeedActor(Guid UserId, UserRole Role, Guid? PartnerId = null);

internal sealed class SeedCurrentUser : ICurrentUser
{
    private SeedActor? _actor;

    public bool IsAuthenticated => _actor is not null;

    public Guid? UserId => _actor?.UserId;

    public UserRole? Role => _actor?.Role;

    public Guid? PartnerId => _actor?.PartnerId;

    public void Act(SeedActor? actor) => _actor = actor;
}

internal sealed class CapturedMessages
{
    private readonly ConcurrentQueue<NotificationMessage> _messages = new();

    public void Add(NotificationMessage message) => _messages.Enqueue(message);

    /// <summary>The newest message sent to the destination that matches.</summary>
    public NotificationMessage? Last(Func<NotificationMessage, bool> match) => _messages.Reverse().FirstOrDefault(match);

    public int Count => _messages.Count;
}

internal sealed class CapturingNotificationSender(CapturedMessages messages) : INotificationSender
{
    public Task<Result> SendAsync(NotificationMessage message, CancellationToken cancellationToken = default)
    {
        messages.Add(message);
        return Task.FromResult(Result.Success());
    }
}
