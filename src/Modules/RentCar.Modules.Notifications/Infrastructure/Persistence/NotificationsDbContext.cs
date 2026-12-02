using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Notifications.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Notifications.Infrastructure.Persistence;

/// <summary>Notifications module DbContext. Owns the "notifications" schema only.</summary>
public sealed class NotificationsDbContext(
    DbContextOptions<NotificationsDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "notifications";

    public DbSet<NotificationLog> Logs => Set<NotificationLog>();

    public DbSet<InAppNotification> InApp => Set<InAppNotification>();

    public DbSet<NotificationPreference> Preferences => Set<NotificationPreference>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationsDbContext).Assembly);
    }
}

internal sealed class NotificationLogConfiguration : IEntityTypeConfiguration<NotificationLog>
{
    private static readonly JsonSerializerOptions Json = CreateJson();

    public void Configure(EntityTypeBuilder<NotificationLog> b)
    {
        b.ToTable("notification_log");
        b.HasKey(l => l.Id);
        b.Property(l => l.Id).ValueGeneratedNever();
        b.Property<uint>("RowVersion").IsRowVersion();
        b.Ignore(l => l.DomainEvents);

        b.Property(l => l.IdempotencyKey).HasMaxLength(400);
        b.Property(l => l.Topic).HasMaxLength(60);
        b.Property(l => l.Channel).HasConversion<string>().HasMaxLength(10);
        b.Property(l => l.Status).HasConversion<string>().HasMaxLength(12);
        b.Property(l => l.Destination).HasMaxLength(254);
        b.Property(l => l.Subject).HasMaxLength(300);
        b.Property(l => l.Body).HasMaxLength(8000);
        b.Property(l => l.Language).HasMaxLength(5);
        b.Property(l => l.LastError).HasMaxLength(500);
        b.Property(l => l.ProviderReference).HasMaxLength(200);
        b.Property(l => l.Attachments)
            .HasConversion(
                v => JsonSerializer.Serialize(v, Json),
                json => JsonSerializer.Deserialize<List<StoredAttachment>>(json, Json) ?? new List<StoredAttachment>(),
                new ValueComparer<IReadOnlyList<StoredAttachment>>((x, y) => JsonSerializer.Serialize(x, Json) == JsonSerializer.Serialize(y, Json),
                    v => JsonSerializer.Serialize(v, Json).GetHashCode(), v => v.ToList()))
            .HasColumnType("jsonb");

        b.HasIndex(l => l.IdempotencyKey).IsUnique(); // the same event never sends the same message twice
        b.HasIndex(l => new { l.Status, l.NextAttemptAt });
        b.HasIndex(l => new { l.RecipientUserId, l.QueuedAt });
    }

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

internal sealed class InAppNotificationConfiguration : IEntityTypeConfiguration<InAppNotification>
{
    public void Configure(EntityTypeBuilder<InAppNotification> b)
    {
        b.ToTable("in_app_notifications");
        b.HasKey(n => n.Id);
        b.Property(n => n.Id).ValueGeneratedNever();
        b.Property(n => n.Topic).HasMaxLength(60);
        b.Property(n => n.Title).HasMaxLength(300);
        b.Property(n => n.Body).HasMaxLength(8000);
        b.Ignore(n => n.IsRead);
        b.HasIndex(n => n.LogId).IsUnique();
        b.HasIndex(n => new { n.UserId, n.PostedAt });
        b.HasIndex(n => new { n.UserId, n.ReadAt });
    }
}

internal sealed class NotificationPreferenceConfiguration : IEntityTypeConfiguration<NotificationPreference>
{
    public void Configure(EntityTypeBuilder<NotificationPreference> b)
    {
        b.ToTable("preferences");
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever();
        b.Property(p => p.Topic).HasMaxLength(60);
        b.Property(p => p.Channels).HasConversion<string>().HasMaxLength(40);
        b.HasIndex(p => new { p.UserId, p.Topic }).IsUnique();
    }
}
