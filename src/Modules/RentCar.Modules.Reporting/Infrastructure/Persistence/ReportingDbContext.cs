using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Reporting.Application;
using RentCar.Modules.Reporting.Domain.ReadModel;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Reporting.Infrastructure.Persistence;

/// <summary>Reporting module DbContext. Owns the "reporting" schema only: the read model built from the other modules' events.</summary>
public sealed class ReportingDbContext(
    DbContextOptions<ReportingDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "reporting";

    public DbSet<BookingFact> Bookings => Set<BookingFact>();

    public DbSet<VehicleFact> Vehicles => Set<VehicleFact>();

    public DbSet<VehicleStatusChange> StatusChanges => Set<VehicleStatusChange>();

    public DbSet<CashMovement> CashMovements => Set<CashMovement>();

    public DbSet<InvoiceFact> Invoices => Set<InvoiceFact>();

    public DbSet<DamageFact> Damages => Set<DamageFact>();

    public DbSet<WorkOrderFact> WorkOrders => Set<WorkOrderFact>();

    public DbSet<DocumentFact> Documents => Set<DocumentFact>();

    public DbSet<ScheduledReportRun> Runs => Set<ScheduledReportRun>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReportingDbContext).Assembly);
    }
}

internal static class ReportingMapping
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static PropertyBuilder<decimal> Money(this PropertyBuilder<decimal> property) => property.HasPrecision(12, 2);

    public static PropertyBuilder<decimal?> Money(this PropertyBuilder<decimal?> property) => property.HasPrecision(12, 2);

    public static PropertyBuilder<List<T>> AsJson<T>(this PropertyBuilder<List<T>> property) =>
        property
            .HasConversion(
                value => JsonSerializer.Serialize(value, Json),
                json => JsonSerializer.Deserialize<List<T>>(json, Json) ?? new List<T>(),
                new ValueComparer<List<T>>(
                    (a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json),
                    value => JsonSerializer.Serialize(value, Json).GetHashCode(),
                    value => JsonSerializer.Deserialize<List<T>>(JsonSerializer.Serialize(value, Json), Json)!))
            .HasColumnType("jsonb");
}

internal sealed class BookingFactConfiguration : IEntityTypeConfiguration<BookingFact>
{
    public void Configure(EntityTypeBuilder<BookingFact> b)
    {
        b.ToTable("booking_facts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.VehicleClass).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasMaxLength(30);
        b.Property(x => x.Currency).HasMaxLength(3);
        b.Property(x => x.TotalPrice).Money();
        b.Property(x => x.PaidAmount).Money();
        b.Property(x => x.RefundedAmount).Money();
        b.Property(x => x.ExtrasAmount).Money();
        b.Property(x => x.FeesAmount).Money();
        b.Property(x => x.DamageFeesAmount).Money();
        b.Property(x => x.PenaltyAmount).Money();
        b.Property(x => x.Extras).AsJson();
        b.Ignore(x => x.IsClosed);
        b.HasIndex(x => new { x.PartnerId, x.ClosedAt });
        b.HasIndex(x => new { x.PartnerId, x.PickupAt });
        b.HasIndex(x => new { x.VehicleId, x.PickupAt });
        b.HasIndex(x => x.Status);
    }
}

internal sealed class VehicleFactConfiguration : IEntityTypeConfiguration<VehicleFact>
{
    public void Configure(EntityTypeBuilder<VehicleFact> b)
    {
        b.ToTable("vehicle_facts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Class).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.RegistrationNumber).HasMaxLength(20);
        b.Property(x => x.Make).HasMaxLength(60);
        b.Property(x => x.Model).HasMaxLength(60);
        b.Property(x => x.Status).HasMaxLength(30);
        b.Ignore(x => x.Label);
        b.HasIndex(x => x.PartnerId);
    }
}

internal sealed class VehicleStatusChangeConfiguration : IEntityTypeConfiguration<VehicleStatusChange>
{
    public void Configure(EntityTypeBuilder<VehicleStatusChange> b)
    {
        b.ToTable("vehicle_status_changes");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.FromStatus).HasMaxLength(30);
        b.Property(x => x.ToStatus).HasMaxLength(30);
        b.HasIndex(x => new { x.VehicleId, x.OccurredAt, x.ToStatus }).IsUnique(); // a repeated event is not stored twice
    }
}

internal sealed class CashMovementConfiguration : IEntityTypeConfiguration<CashMovement>
{
    public void Configure(EntityTypeBuilder<CashMovement> b)
    {
        b.ToTable("cash_movements");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Kind).HasMaxLength(20);
        b.Property(x => x.Amount).Money();
        b.Property(x => x.Currency).HasMaxLength(3);
        b.Property(x => x.Method).HasMaxLength(20);
        b.Ignore(x => x.SignedAmount);
        b.HasIndex(x => new { x.PartnerId, x.OccurredAt });
    }
}

internal sealed class InvoiceFactConfiguration : IEntityTypeConfiguration<InvoiceFact>
{
    public void Configure(EntityTypeBuilder<InvoiceFact> b)
    {
        b.ToTable("invoice_facts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Number).HasMaxLength(40);
        b.Property(x => x.Type).HasMaxLength(30);
        b.Property(x => x.TotalGross).Money();
        b.Property(x => x.Currency).HasMaxLength(3);
        b.HasIndex(x => new { x.PartnerId, x.IssuedAt });
    }
}

internal sealed class DamageFactConfiguration : IEntityTypeConfiguration<DamageFact>
{
    public void Configure(EntityTypeBuilder<DamageFact> b)
    {
        b.ToTable("damage_facts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Description).HasMaxLength(1000);
        b.Property(x => x.Status).HasMaxLength(20);
        b.Property(x => x.SuggestedCost).Money();
        b.Property(x => x.EstimatedCost).Money();
        b.Property(x => x.ApprovedAmount).Money();
        b.Property(x => x.ClientCharge).Money();
        b.Property(x => x.Currency).HasMaxLength(3);
        b.Ignore(x => x.Cost);
        b.Ignore(x => x.Recovered);
        b.HasIndex(x => new { x.PartnerId, x.OpenedAt });
        b.HasIndex(x => x.Status);
    }
}

internal sealed class WorkOrderFactConfiguration : IEntityTypeConfiguration<WorkOrderFact>
{
    public void Configure(EntityTypeBuilder<WorkOrderFact> b)
    {
        b.ToTable("work_order_facts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Number).HasMaxLength(40);
        b.Property(x => x.Kind).HasMaxLength(30);
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.TotalCost).Money();
        b.Property(x => x.Currency).HasMaxLength(3);
        b.HasIndex(x => new { x.VehicleId, x.ClosedAt });
    }
}

internal sealed class DocumentFactConfiguration : IEntityTypeConfiguration<DocumentFact>
{
    public void Configure(EntityTypeBuilder<DocumentFact> b)
    {
        b.ToTable("document_facts");
        b.HasKey(x => new { x.VehicleId, x.Type });
        b.Property(x => x.Type).HasMaxLength(20);
        b.HasIndex(x => new { x.PartnerId, x.ExpiresOn });
    }
}

internal sealed class ScheduledReportRunConfiguration : IEntityTypeConfiguration<ScheduledReportRun>
{
    public void Configure(EntityTypeBuilder<ScheduledReportRun> b)
    {
        b.ToTable("scheduled_report_runs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Key).HasMaxLength(100);
        b.HasIndex(x => x.Key).IsUnique();
    }
}

/// <summary>EF Core implementation of the read-model store.</summary>
internal sealed class ReportingStore(ReportingDbContext db) : IReportingStore
{
    public IQueryable<BookingFact> Bookings => db.Bookings;

    public IQueryable<VehicleFact> Vehicles => db.Vehicles;

    public IQueryable<VehicleStatusChange> StatusChanges => db.StatusChanges;

    public IQueryable<CashMovement> CashMovements => db.CashMovements;

    public IQueryable<InvoiceFact> Invoices => db.Invoices;

    public IQueryable<DamageFact> Damages => db.Damages;

    public IQueryable<WorkOrderFact> WorkOrders => db.WorkOrders;

    public IQueryable<DocumentFact> Documents => db.Documents;

    public IQueryable<ScheduledReportRun> Runs => db.Runs;

    public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default) =>
        EntityFrameworkQueryableExtensions.ToListAsync(query, cancellationToken);

    public void Add<T>(T entity) where T : class => db.Add(entity);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => db.SaveChangesAsync(cancellationToken);

    public async Task ReplaceAllAsync(ReadModelSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.Bookings.ExecuteDeleteAsync(cancellationToken);
        await db.Vehicles.ExecuteDeleteAsync(cancellationToken);
        await db.CashMovements.ExecuteDeleteAsync(cancellationToken);
        await db.Invoices.ExecuteDeleteAsync(cancellationToken);
        await db.Damages.ExecuteDeleteAsync(cancellationToken);
        await db.WorkOrders.ExecuteDeleteAsync(cancellationToken);
        await db.Documents.ExecuteDeleteAsync(cancellationToken);

        db.Bookings.AddRange(snapshot.Bookings);
        db.Vehicles.AddRange(snapshot.Vehicles);
        db.CashMovements.AddRange(snapshot.CashMovements);
        db.Invoices.AddRange(snapshot.Invoices);
        db.Damages.AddRange(snapshot.Damages);
        db.WorkOrders.AddRange(snapshot.WorkOrders);
        db.Documents.AddRange(snapshot.Documents);
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }
}
