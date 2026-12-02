using System.Net;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RentCar.Modules.Bookings.Infrastructure.Persistence;
using RentCar.Modules.Contracts.Infrastructure.Persistence;
using RentCar.Modules.Fleet.Infrastructure.Persistence;
using RentCar.Modules.Identity.Infrastructure.Persistence;
using RentCar.Modules.Inspections.Infrastructure.Persistence;
using RentCar.Modules.Maintenance.Infrastructure.Persistence;
using RentCar.Modules.Notifications.Infrastructure.Persistence;
using RentCar.Modules.Partners.Infrastructure.Persistence;
using RentCar.Modules.Payments.Infrastructure.Persistence;
using RentCar.Modules.Pricing.Infrastructure.Persistence;
using RentCar.Modules.Reporting.Infrastructure.Persistence;
using RentCar.Shared.Api;
using IPNetwork = System.Net.IPNetwork;

namespace RentCar.Api.Platform;

/// <summary>A window of a rate limit (<c>RateLimiting:{Policy}</c>).</summary>
public sealed class RateLimitWindow
{
    public int PermitLimit { get; set; }

    public int WindowSeconds { get; set; }
}

public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public RateLimitWindow Auth { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };

    public RateLimitWindow Otp { get; set; } = new() { PermitLimit = 10, WindowSeconds = 600 };

    public RateLimitWindow OtpPerIp { get; set; } = new() { PermitLimit = 30, WindowSeconds = 600 };

    public RateLimitWindow Public { get; set; } = new() { PermitLimit = 120, WindowSeconds = 60 };
}

/// <summary>Every module's DbContext (database health check, <c>migrate</c> command).</summary>
internal static class ModuleDatabases
{
    public static readonly Type[] Contexts =
    [
        typeof(IdentityDbContext), typeof(PartnersDbContext), typeof(FleetDbContext), typeof(PricingDbContext), typeof(BookingDbContext),
        typeof(PaymentsDbContext), typeof(ContractsDbContext), typeof(InspectionsDbContext), typeof(MaintenanceDbContext),
        typeof(NotificationsDbContext), typeof(ReportingDbContext)
    ];

    /// <summary>Applies the pending migrations of every module, in dependency-free order (each module has its own schema).</summary>
    public static async Task MigrateAsync(IServiceProvider services, ILogger logger, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        foreach (var type in Contexts)
        {
            var db = (DbContext)scope.ServiceProvider.GetRequiredService(type);
            var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
            await db.Database.MigrateAsync(ct);
            logger.LogInformation("{Context}: {Count} migration(s) applied {Names}", type.Name, pending.Count, pending);
        }
    }
}

/// <summary>PostgreSQL reachable and every module's schema migrated (Degraded when a migration is pending).</summary>
internal sealed class DatabaseHealthCheck(IServiceProvider services) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var pending = new Dictionary<string, object>();
        try
        {
            var first = (DbContext)scope.ServiceProvider.GetRequiredService(ModuleDatabases.Contexts[0]);
            if (!await first.Database.CanConnectAsync(cancellationToken)) return HealthCheckResult.Unhealthy("PostgreSQL is not reachable.");

            foreach (var type in ModuleDatabases.Contexts)
            {
                var db = (DbContext)scope.ServiceProvider.GetRequiredService(type);
                var missing = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
                if (missing.Count > 0) pending[type.Name] = missing;
            }
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL check failed.", ex);
        }

        return pending.Count == 0
            ? HealthCheckResult.Healthy($"Connected; {ModuleDatabases.Contexts.Length} module schemas up to date.")
            : HealthCheckResult.Degraded("Pending migrations.", data: pending);
    }
}

internal static class PlatformServiceExtensions
{
    public const string CorsPolicy = "frontend";

    /// <summary>Security, error handling, validation, rate limiting, CORS, forwarded headers, health checks.</summary>
    public static IServiceCollection AddPlatform(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails(options => options.CustomizeProblemDetails = ctx => ProblemDetailsEnrichment.Enrich(ctx.ProblemDetails, ctx.HttpContext));
        services.Configure<MvcOptions>(options =>
        {
            options.Filters.Add<FluentValidationActionFilter>();
            options.Filters.Add<ProblemDetailsResultFilter>();
            options.Filters.Add<AdminAuditFilter>(); // every change made by an Admin goes to the audit journal (Identity)
        });
        services.Configure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = context =>
            FluentValidationActionFilter.ValidationProblem(context.ModelState
                .Where(e => e.Value?.Errors.Count > 0)
                .ToDictionary(e => e.Key, e => e.Value!.Errors.Select(x => string.IsNullOrEmpty(x.ErrorMessage) ? "The value is not valid." : x.ErrorMessage).ToArray())));

        // ---- Reverse proxy: trust X-Forwarded-For / -Proto only from the configured proxies (client IP for OTP / signatures / limits) ----
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            options.ForwardLimit = configuration.GetValue("ForwardedHeaders:ForwardLimit", 1);
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var proxy in configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? []) options.KnownProxies.Add(IPAddress.Parse(proxy));
            foreach (var network in configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? []) options.KnownIPNetworks.Add(IPNetwork.Parse(network));
            if (options.KnownProxies.Count == 0 && options.KnownIPNetworks.Count == 0) options.KnownProxies.Add(IPAddress.Loopback); // a proxy on the same host
        });

        // ---- CORS for the SPA (SignalR needs credentials) ----
        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        services.AddCors(options => options.AddPolicy(CorsPolicy, policy =>
        {
            if (origins.Length > 0) policy.WithOrigins(origins).AllowCredentials();
            policy.AllowAnyHeader()
                .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
                .WithExposedHeaders(CorrelationIdMiddleware.HeaderName, "Content-Disposition", "Retry-After")
                .SetPreflightMaxAge(TimeSpan.FromHours(1));
        }));

        // ---- Rate limiting ----
        var limits = configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>() ?? new RateLimitingOptions();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                var http = context.HttpContext;
                var problem = new ProblemDetails { Status = 429, Title = "RateLimited", Detail = "Too many requests; try again later." };
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                    problem.Extensions["retryAfterSeconds"] = (int)Math.Ceiling(retryAfter.TotalSeconds);
                }

                ProblemDetailsEnrichment.Enrich(problem, http);
                await http.Response.WriteAsJsonAsync(problem, (JsonSerializerOptions?)null, "application/problem+json", ct);
            };

            options.AddPolicy(RateLimitPolicies.Auth, http => Fixed($"ip:{ClientIp(http)}", limits.Auth));
            options.AddPolicy(RateLimitPolicies.Public, http => Fixed($"ip:{ClientIp(http)}", limits.Public));
            // OTP: per client (the signed-in user) — and, globally below, per IP across all clients.
            options.AddPolicy(RateLimitPolicies.Otp, http => Fixed(http.User.FindFirst("sub")?.Value is { } user ? $"user:{user}" : $"ip:{ClientIp(http)}", limits.Otp));
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                http.Request.Method == HttpMethods.Post && http.Request.Path.Value?.EndsWith("/otp", StringComparison.OrdinalIgnoreCase) == true
                    ? Fixed($"otp-ip:{ClientIp(http)}", limits.OtpPerIp)
                    : RateLimitPartition.GetNoLimiter("none"));
        });

        // ---- Health: database + migrations here; outbox and jobs come from the shared kernel ----
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);
        return services;
    }

    public static WebApplication UsePlatform(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseExceptionHandler();
        app.UseStatusCodePages(); // empty 401 / 403 / 404 / 405 → ProblemDetails
        app.UseMiddleware<SecurityHeadersMiddleware>();
        if (!app.Environment.IsDevelopment()) app.UseHsts();
        return app;
    }

    public static void MapHealth(this WebApplication app)
    {
        app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = WriteHealthAsync }).AllowAnonymous();
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false, ResponseWriter = WriteHealthAsync }).AllowAnonymous();
    }

    private static RateLimitPartition<string> Fixed(string key, RateLimitWindow window) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, window.PermitLimit),
            Window = TimeSpan.FromSeconds(Math.Max(1, window.WindowSeconds)),
            QueueLimit = 0
        });

    /// <summary>The client's IP (after ForwardedHeaders, i.e. the real client behind a trusted proxy).</summary>
    private static string ClientIp(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static Task WriteHealthAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            durationMs = (int)report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.ToDictionary(e => e.Key, e => new
            {
                status = e.Value.Status.ToString(),
                description = e.Value.Description,
                data = e.Value.Data.Count == 0 ? null : e.Value.Data,
                error = e.Value.Exception?.Message
            })
        });
    }
}
