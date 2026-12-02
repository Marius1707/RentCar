using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Application.Channels;
using RentCar.Modules.Notifications.Application.Dispatch;
using RentCar.Modules.Notifications.Application.Jobs;
using RentCar.Modules.Notifications.Application.Observers;
using RentCar.Modules.Notifications.Application.Translation;
using RentCar.Modules.Notifications.Infrastructure;
using RentCar.Modules.Notifications.Infrastructure.Channels;
using RentCar.Modules.Notifications.Infrastructure.Channels.Sms;
using RentCar.Modules.Notifications.Infrastructure.Persistence;
using RentCar.Modules.Notifications.Infrastructure.Realtime;
using RentCar.Shared.Events;
using RentCar.Shared.Modules;

namespace RentCar.Modules.Notifications;

public sealed class NotificationsModule : IModule
{
    public const string ConnectionStringName = "RentCar";

    public string Name => "Notifications";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddDbContext<NotificationsDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", NotificationsDbContext.Schema)));
        services.AddScoped<INotificationStore, NotificationStore>();
        services.AddOptions<NotificationsOptions>().Bind(configuration.GetSection(NotificationsOptions.SectionName));

        // ---- OBSERVER: the subject and its observers (a new observer = one more registration) ----
        services.AddScoped<INotificationObserver, ClientNotificationObserver>();
        services.AddScoped<INotificationObserver, OperatorNotificationObserver>();
        services.AddScoped<INotificationObserver, MechanicNotificationObserver>();
        services.AddScoped<INotificationObserver, AdminNotificationObserver>();
        services.AddScoped<INotificationEventPublisher, NotificationEventPublisher>();

        // The other modules' integration events (through their outboxes) feed the subject
        services.AddScoped<NotificationContext>();
        services.AddScoped<IntegrationEventTranslator>();
        AddTranslation<BookingStatusChangedIntegrationEvent>(services);
        AddTranslation<BookingExtendedIntegrationEvent>(services);
        AddTranslation<BookingVehicleChangedIntegrationEvent>(services);
        AddTranslation<ContractToSignIntegrationEvent>(services);
        AddTranslation<VehicleInspectedIntegrationEvent>(services);
        AddTranslation<DamageCaseOpenedIntegrationEvent>(services);
        AddTranslation<DamageCaseEstimatedIntegrationEvent>(services);
        AddTranslation<InvoiceIssuedIntegrationEvent>(services);
        AddTranslation<DepositReleasedIntegrationEvent>(services);
        AddTranslation<MaintenanceAlertIntegrationEvent>(services);
        AddTranslation<WorkOrderClosedIntegrationEvent>(services);

        // Templates, preferences, log + retries
        services.AddScoped<PreferenceService>();
        services.AddScoped<AttachmentStore>();
        services.AddScoped<NotificationDelivery>();
        services.AddScoped<INotificationDispatcher, NotificationDispatcher>();
        services.AddScoped<INotificationSender, NotificationSender>(); // the real sender (replaces the stub)
        services.AddScoped<IPersonalDataExporter, NotificationsPersonalDataExporter>(); // GDPR export
        services.AddScoped<IDomainEventHandler<CustomerErasedIntegrationEvent>, CustomerErasedNotificationsHandler>(); // GDPR erasure (Identity)

        // ---- ADAPTER: the channels behind INotificationChannel ----
        services.AddSignalR();
        services.AddScoped<IRealtimeNotifier, SignalRRealtimeNotifier>();
        services.AddScoped<INotificationChannel, InAppChannel>();

        services.AddScoped<INotificationChannel, EmailChannel>();
        services.AddScoped<SmtpMailTransport>();
        services.AddScoped<PickupDirectoryMailTransport>();
        services.AddScoped<IMailTransport>(sp =>
            sp.GetRequiredService<IOptions<NotificationsOptions>>().Value.Email.Mode.Equals("Smtp", StringComparison.OrdinalIgnoreCase)
                ? sp.GetRequiredService<SmtpMailTransport>()
                : sp.GetRequiredService<PickupDirectoryMailTransport>());

        services.AddScoped(sp => new FakeOrangeSmsApi(SmsOutboxDirectory(sp), sp.GetRequiredService<TimeProvider>()));
        services.AddScoped(sp => new FakeMoldcellSmsClient(SmsOutboxDirectory(sp), sp.GetRequiredService<TimeProvider>()));
        services.AddScoped<FakeOrangeSmsAdapter>();
        services.AddScoped<FakeMoldcellSmsAdapter>();
        services.AddScoped<INotificationChannel>(sp =>
            sp.GetRequiredService<IOptions<NotificationsOptions>>().Value.Sms.Provider.Equals("Moldcell", StringComparison.OrdinalIgnoreCase)
                ? sp.GetRequiredService<FakeMoldcellSmsAdapter>()
                : sp.GetRequiredService<FakeOrangeSmsAdapter>());

        // Jobs and API
        services.AddScoped<ReminderService>();
        services.AddScoped<INotificationsApi, NotificationsApi>();
        services.AddHostedService<NotificationRetryBackgroundService>();
        services.AddHostedService<NotificationJobsBackgroundService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHub<NotificationsHub>(NotificationsHub.Path);
    }

    private static void AddTranslation<TEvent>(IServiceCollection services) where TEvent : IDomainEvent =>
        services.AddScoped<IDomainEventHandler<TEvent>>(sp => (IDomainEventHandler<TEvent>)(object)sp.GetRequiredService<IntegrationEventTranslator>());

    private static string SmsOutboxDirectory(IServiceProvider sp)
    {
        var configured = sp.GetRequiredService<IOptions<NotificationsOptions>>().Value.Sms.OutboxDirectory;
        return Path.IsPathRooted(configured) ? configured : Path.Combine(sp.GetRequiredService<IHostEnvironment>().ContentRootPath, configured);
    }
}

public static class NotificationsModuleExtensions
{
    /// <summary>Registers Notifications: Observer (publisher + observers), channels (in-app / SignalR, e-mail / MailKit, SMS adapters), log, jobs.</summary>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModule<NotificationsModule>(configuration);
}
