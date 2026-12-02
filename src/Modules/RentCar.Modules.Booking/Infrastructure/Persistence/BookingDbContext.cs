using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Bookings.Infrastructure.Persistence;

/// <summary>Booking module DbContext. Owns the "booking" schema only.</summary>
public sealed class BookingDbContext(
    DbContextOptions<BookingDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "booking";

    /// <summary>Exclusion constraint created by the migration (EF Core cannot model it).</summary>
    public const string NoOverlapConstraint = "ex_bookings_vehicle_no_overlap";

    public DbSet<Booking> Bookings => Set<Booking>();

    public DbSet<BookingPolicy> Policies => Set<BookingPolicy>();

    public DbSet<BookingAuditEntry> AuditLog => Set<BookingAuditEntry>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("btree_gist"); // uuid equality inside a GiST exclusion constraint
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BookingDbContext).Assembly);
    }
}

internal sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.ToTable("bookings", t => t.HasCheckConstraint("ck_bookings_interval", "\"ReturnAt\" > \"PickupAt\" AND \"BlockedUntil\" >= \"ReturnAt\""));

        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();

        builder.Property(b => b.Status).HasConversion<string>().HasMaxLength(30);
        builder.Property(b => b.VehicleClass).HasConversion<string>().HasMaxLength(20);
        builder.Property(b => b.PromoCode).HasMaxLength(40);
        builder.Property(b => b.Currency).HasMaxLength(3);
        builder.Property(b => b.CancellationReason).HasMaxLength(500);
        builder.Property(b => b.RejectionReason).HasMaxLength(500);
        builder.Property(b => b.ContractNumber).HasMaxLength(50);
        builder.Property(b => b.PaymentMethod).HasConversion<string>().HasMaxLength(20);

        foreach (var money in new[] { nameof(Booking.TotalPrice), nameof(Booking.DepositAmount), nameof(Booking.PaidAmount), nameof(Booking.RefundedAmount) })
        {
            builder.Property<decimal>(money).HasPrecision(12, 2);
        }

        builder.OwnsMany(b => b.Extras, e =>
        {
            e.ToJson("extras");
            e.Property(x => x.Type).HasConversion<string>();
        });
        builder.Navigation(b => b.Extras).HasField("_extras").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.OwnsMany(b => b.PriceLines, l => l.ToJson("price_lines"));
        builder.Navigation(b => b.PriceLines).HasField("_priceLines").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.OwnsMany(b => b.Charges, c =>
        {
            c.ToJson("charges");
            c.Property(x => x.Kind).HasConversion<string>();
        });
        builder.Navigation(b => b.Charges).HasField("_charges").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Ignore(b => b.State);
        builder.Ignore(b => b.DomainEvents);
        builder.Ignore(b => b.NetPaid);
        builder.Ignore(b => b.IsOneWay);
        builder.Ignore(b => b.ChargedDays);

        // Optimistic concurrency on PostgreSQL's xmin.
        builder.Property<uint>("Version").IsRowVersion();

        builder.HasIndex(b => b.CustomerId);
        builder.HasIndex(b => new { b.PartnerId, b.PickupAt });
        builder.HasIndex(b => new { b.VehicleId, b.PickupAt });
        builder.HasIndex(b => new { b.Status, b.HoldExpiresAt });
    }
}

internal sealed class BookingPolicyConfiguration : IEntityTypeConfiguration<BookingPolicy>
{
    public void Configure(EntityTypeBuilder<BookingPolicy> builder)
    {
        builder.ToTable("policies");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        foreach (var amount in new[] { nameof(BookingPolicy.ExtraKmFee), nameof(BookingPolicy.FuelFeePerPercent), nameof(BookingPolicy.LateFeePerHour), nameof(BookingPolicy.CleaningFee) })
        {
            builder.Property<decimal>(amount).HasPrecision(12, 2);
        }

        builder.Property(p => p.NoShowPenaltyPercent).HasPrecision(5, 2);

        builder.OwnsMany(p => p.CancellationTiers, t => t.ToJson("cancellation_tiers"));
        builder.Navigation(p => p.CancellationTiers).HasField("_cancellationTiers").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Property<uint>("Version").IsRowVersion();
        builder.Ignore(p => p.DomainEvents);
        builder.HasIndex(p => p.PartnerId).IsUnique();
    }
}

internal sealed class BookingAuditEntryConfiguration : IEntityTypeConfiguration<BookingAuditEntry>
{
    public void Configure(EntityTypeBuilder<BookingAuditEntry> builder)
    {
        builder.ToTable("audit_log");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Action).HasMaxLength(50);
        builder.Property(a => a.Kind).HasConversion<string>().HasMaxLength(10);
        builder.Property(a => a.Parameters).HasColumnType("jsonb");
        builder.Property(a => a.UndoState).HasColumnType("jsonb");
        builder.Property(a => a.PerformedByRole).HasMaxLength(20);
        builder.Property(a => a.ErrorCode).HasMaxLength(100);

        builder.HasIndex(a => new { a.BookingId, a.PerformedAt });
        builder.HasIndex(a => new { a.PartnerId, a.PerformedAt });
    }
}
