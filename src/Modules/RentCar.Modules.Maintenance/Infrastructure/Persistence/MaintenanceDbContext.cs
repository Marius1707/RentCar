using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Maintenance.Infrastructure.Persistence;

/// <summary>Maintenance module DbContext. Owns the "maintenance" schema only.</summary>
public sealed class MaintenanceDbContext(
    DbContextOptions<MaintenanceDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "maintenance";

    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();

    public DbSet<MaintenancePlan> Plans => Set<MaintenancePlan>();

    public DbSet<ServiceRecord> ServiceRecords => Set<ServiceRecord>();

    public DbSet<Workshop> Workshops => Set<Workshop>();

    public DbSet<ServiceHold> Holds => Set<ServiceHold>();

    public DbSet<MaintenanceAlert> Alerts => Set<MaintenanceAlert>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MaintenanceDbContext).Assembly);
    }
}

internal static class MaintenanceMapping
{
    private static readonly JsonSerializerOptions Json = CreateJson();

    public static void Aggregate<T>(this EntityTypeBuilder<T> builder, string table) where T : AggregateRoot
    {
        builder.ToTable(table);
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.Ignore(e => e.DomainEvents);
    }

    public static void Entity<T>(this EntityTypeBuilder<T> builder, string table) where T : BaseEntity
    {
        builder.ToTable(table);
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
    }

    public static PropertyBuilder<decimal> Money(this PropertyBuilder<decimal> property) => property.HasPrecision(12, 2);

    /// <summary>An immutable value (record, list) stored as jsonb.</summary>
    public static PropertyBuilder<T> AsJson<T>(this PropertyBuilder<T> property) where T : class? =>
        property
            .HasConversion(
                value => Serialize(value),
                json => Deserialize<T>(json),
                new ValueComparer<T>((a, b) => Serialize(a) == Serialize(b), value => Serialize(value).GetHashCode(), value => Deserialize<T>(Serialize(value))))
            .HasColumnType("jsonb");

    private static string Serialize<T>(T? value) => JsonSerializer.Serialize(value, Json);

    private static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Json)!;

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

internal sealed class WorkOrderConfiguration : IEntityTypeConfiguration<WorkOrder>
{
    public void Configure(EntityTypeBuilder<WorkOrder> b)
    {
        b.Aggregate("work_orders");
        b.Property(o => o.Number).HasMaxLength(30);
        b.Property(o => o.Kind).HasConversion<string>().HasMaxLength(30);
        b.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.Title).HasMaxLength(200);
        b.Property(o => o.Description).HasMaxLength(2000);
        b.Property(o => o.PlanTaskCode).HasMaxLength(30);
        b.Property(o => o.WorkshopName).HasMaxLength(200);
        b.Property(o => o.HourlyRate).Money();
        b.Property(o => o.LaborHours).HasPrecision(8, 2);
        b.Property(o => o.EstimatedHours).HasPrecision(8, 2);
        b.Property(o => o.Diagnosis).HasMaxLength(2000);
        b.Property(o => o.WorkNotes).HasMaxLength(2000);
        b.Property(o => o.CancelReason).HasMaxLength(500);
        b.Property(o => o.Parts).AsJson();
        b.Property(o => o.Steps).AsJson();
        b.Property(o => o.QualityFindings).AsJson();
        b.Property(o => o.AffectedBookings).AsJson();
        foreach (var computed in new[] { nameof(WorkOrder.IsExternal), nameof(WorkOrder.PartsCost), nameof(WorkOrder.LaborCost), nameof(WorkOrder.TotalCost),
                     nameof(WorkOrder.EstimatedDuration), nameof(WorkOrder.ActualDuration), nameof(WorkOrder.CurrentStep), nameof(WorkOrder.IsFinished) })
        {
            b.Ignore(computed);
        }

        b.HasIndex(o => new { o.PartnerId, o.Status });
        b.HasIndex(o => new { o.VehicleId, o.ClosedAt });
        b.HasIndex(o => o.DamageCaseId).IsUnique().HasFilter("\"DamageCaseId\" IS NOT NULL"); // one repair per damage case
    }
}

internal sealed class MaintenancePlanConfiguration : IEntityTypeConfiguration<MaintenancePlan>
{
    public void Configure(EntityTypeBuilder<MaintenancePlan> b)
    {
        b.Aggregate("plans");
        b.Property(p => p.Name).HasMaxLength(200);
        b.Property(p => p.Make).HasMaxLength(100);
        b.Property(p => p.Model).HasMaxLength(100);
        b.Property(p => p.VehicleClass).HasConversion<string>().HasMaxLength(20);
        b.Property(p => p.Tasks).AsJson();
        b.Ignore(p => p.Specificity);
        b.HasIndex(p => p.PartnerId);
    }
}

internal sealed class ServiceRecordConfiguration : IEntityTypeConfiguration<ServiceRecord>
{
    public void Configure(EntityTypeBuilder<ServiceRecord> b)
    {
        b.Entity("service_records");
        b.Property(r => r.TaskCode).HasMaxLength(30);
        b.Property(r => r.Note).HasMaxLength(500);
        b.HasIndex(r => new { r.VehicleId, r.TaskCode, r.DoneOn });
    }
}

internal sealed class WorkshopConfiguration : IEntityTypeConfiguration<Workshop>
{
    public void Configure(EntityTypeBuilder<Workshop> b)
    {
        b.Aggregate("workshops");
        b.Property(w => w.Name).HasMaxLength(200);
        b.Property(w => w.ContactPerson).HasMaxLength(200);
        b.Property(w => w.Phone).HasMaxLength(30);
        b.Property(w => w.Email).HasMaxLength(254);
        b.Property(w => w.Address).HasMaxLength(300);
        b.Property(w => w.Specialties).HasMaxLength(300);
        b.Property(w => w.HourlyRate).Money();
        b.HasIndex(w => w.PartnerId);
    }
}

internal sealed class ServiceHoldConfiguration : IEntityTypeConfiguration<ServiceHold>
{
    public void Configure(EntityTypeBuilder<ServiceHold> b)
    {
        b.Aggregate("service_holds");
        b.Property(h => h.Reason).HasConversion<string>().HasMaxLength(30);
        b.Property(h => h.Description).HasMaxLength(300);
        b.Ignore(h => h.IsOpen);
        b.HasIndex(h => new { h.VehicleId, h.ReleasedAt });
    }
}

internal sealed class MaintenanceAlertConfiguration : IEntityTypeConfiguration<MaintenanceAlert>
{
    public void Configure(EntityTypeBuilder<MaintenanceAlert> b)
    {
        b.Entity("alerts");
        b.Ignore(a => a.DomainEvents);
        b.Property(a => a.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(a => a.Key).HasMaxLength(100);
        b.Property(a => a.Level).HasMaxLength(20);
        b.Property(a => a.Message).HasMaxLength(500);
        b.HasIndex(a => new { a.Kind, a.VehicleId, a.Key, a.Level }).IsUnique(); // each level sent once
    }
}
