using System.Text.Json.Serialization;
using RentCar.Api.OpenApi;
using RentCar.Api.Platform;
using RentCar.Api.Seeding;
using RentCar.Modules.Bookings;
using RentCar.Modules.Contracts;
using RentCar.Modules.Fleet;
using RentCar.Modules.Identity;
using RentCar.Modules.Inspections;
using RentCar.Modules.Maintenance;
using RentCar.Modules.Notifications;
using RentCar.Modules.Partners;
using RentCar.Modules.Payments;
using RentCar.Modules.Pricing;
using RentCar.Modules.Reporting;
using RentCar.Shared.Modules;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
var seeding = DemoSeedHost.IsRequested(args); // "dotnet run -- seed": demo data through the real services (Development)
if (seeding) DemoSeedHost.ConfigureServices(builder.Services, builder.Configuration);

// Structured logs: every line carries the request's CorrelationId (X-Correlation-Id) when there is one.
builder.Host.UseSerilog((context, logger) => logger
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "RentCar")
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {CorrelationId} {SourceContext}: {Message:lj}{NewLine}{Exception}"));

builder.Services
    .AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// The OpenAPI schema generator reads the HTTP JSON options: enums are strings there too (with their values in the document).
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
    options.AddSchemaTransformer<StrictNumberSchemaTransformer>(); // numbers are "number" (not "number | string") for the generated frontend client
});
// Platform: ProblemDetails everywhere, unified validation, rate limiting, CORS, forwarded headers, security headers, health checks.
builder.Services.AddPlatform(builder.Configuration);

// Modules (DI only — every module registers its own services, DbContext and controllers).
builder.Services.AddSharedKernel(builder.Configuration); // dispatcher, ICurrentUser, IClock (Europe/Chisinau), outbox options
builder.Services.AddIdentityModule(builder.Configuration);   // also JWT authentication + authorization
builder.Services.AddPartnersModule(builder.Configuration);
builder.Services.AddFleetModule(builder.Configuration);
builder.Services.AddPricingModule(builder.Configuration);
builder.Services.AddBookingModule(builder.Configuration);

builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddContractsModule(builder.Configuration);   // Builder + Memento, OTP / drawn signatures, PDF

builder.Services.AddInspectionsModule(builder.Configuration); // Factory Method, Composite + Visitor, damage cases
builder.Services.AddMaintenanceModule(builder.Configuration);  // Template Method (work orders) + Mediator (vehicle to / from service)

// Notifications: Observer over the integration events + channels (in-app / SignalR, e-mail / MailKit, SMS adapters).
builder.Services.AddNotificationsModule(builder.Configuration);

// Reporting: read model from the other modules' events; Bridge (reports × PDF / Excel / CSV / JSON), Template Method (report generation),
// Proxy with cache (dashboard) behind the multi-tenant proxy; weekly report by e-mail.
builder.Services.AddReportingModule(builder.Configuration);
if (seeding) DemoSeedHost.ReplaceNotificationSender(builder.Services);

var app = builder.Build();

app.UsePlatform(); // forwarded headers, correlation id, exception handler, security headers, HSTS
app.UseSerilogRequestLogging(options => options.EnrichDiagnosticContext = (diagnostics, http) =>
    diagnostics.Set("UserId", http.User.FindFirst("sub")?.Value ?? "-"));

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(); // UI at /scalar
}

app.UseHttpsRedirection();
app.UseCors(PlatformServiceExtensions.CorsPolicy);
app.UseAuthentication();
app.UseRateLimiter(); // after authentication: the OTP limit is per signed-in client
app.UseAuthorization();

app.MapControllers();
app.MapModules();
app.MapHealth(); // /health (database + migrations, outbox, jobs), /health/live

// Commands: "migrate" applies every module's migrations; "seed" migrates and fills the demo data. Both exit afterwards.
if (args.Contains("migrate"))
{
    await ModuleDatabases.MigrateAsync(app.Services, app.Logger);
    return;
}

if (seeding)
{
    Environment.ExitCode = await DemoSeedHost.RunAsync(app);
    return;
}

app.Run();
