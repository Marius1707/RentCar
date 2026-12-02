using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Inspections.Domain;
using RentCar.Shared.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Inspections.Infrastructure.Persistence;

/// <summary>Inspections module DbContext. Owns the "inspections" schema only.</summary>
public sealed class InspectionsDbContext(
    DbContextOptions<InspectionsDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "inspections";

    public DbSet<Inspection> Inspections => Set<Inspection>();

    public DbSet<Damage> Damages => Set<Damage>();

    public DbSet<DamageCase> DamageCases => Set<DamageCase>();

    public DbSet<DamageRateCard> RateCards => Set<DamageRateCard>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InspectionsDbContext).Assembly);
    }
}

internal static class InspectionsMapping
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

    public static PropertyBuilder<decimal> Money(this PropertyBuilder<decimal> property) => property.HasPrecision(12, 2);

    public static PropertyBuilder<decimal?> Money(this PropertyBuilder<decimal?> property) => property.HasPrecision(12, 2);

    /// <summary>An immutable value (record, list, dictionary) stored as jsonb.</summary>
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

/// <summary>Pickup / Return / Maintenance inspections in one table (TPH, discriminator = Kind).</summary>
internal sealed class InspectionConfiguration : IEntityTypeConfiguration<Inspection>
{
    public void Configure(EntityTypeBuilder<Inspection> b)
    {
        b.Aggregate("inspections");
        b.Property(i => i.Kind).HasConversion<string>().HasMaxLength(20);
        b.HasDiscriminator(i => i.Kind)
            .HasValue<PickupInspection>(InspectionKind.Pickup)
            .HasValue<ReturnInspection>(InspectionKind.Return)
            .HasValue<MaintenanceInspection>(InspectionKind.Maintenance);
        b.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(i => i.EnergySource).HasConversion<string>().HasMaxLength(10);
        b.Property(i => i.Notes).HasMaxLength(1000);
        b.Property(i => i.ContentHash).HasMaxLength(64);
        b.Property(i => i.Checklist).AsJson();
        b.Property(i => i.Confirmation).AsJson();
        b.Ignore(i => i.NewDamages); // computed view of Damages, not a second relationship

        b.HasMany(i => i.Damages).WithOne().HasForeignKey(d => d.InspectionId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(i => i.Damages).HasField("_damages").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        // One pickup and one return inspection per booking.
        b.HasIndex(i => new { i.BookingId, i.Kind }).IsUnique().HasFilter("\"BookingId\" IS NOT NULL");
        b.HasIndex(i => new { i.VehicleId, i.StartedAt });
        b.HasIndex(i => new { i.PartnerId, i.Status });
    }
}

internal sealed class ReturnInspectionConfiguration : IEntityTypeConfiguration<ReturnInspection>
{
    public void Configure(EntityTypeBuilder<ReturnInspection> b)
    {
        b.Ignore(r => r.DrivenKm);
        b.Ignore(r => r.MissingFuelPercent);
    }
}

internal sealed class MaintenanceInspectionConfiguration : IEntityTypeConfiguration<MaintenanceInspection>
{
    public void Configure(EntityTypeBuilder<MaintenanceInspection> b) => b.Property(m => m.Reason).HasMaxLength(300);
}

internal sealed class DamageConfiguration : IEntityTypeConfiguration<Damage>
{
    public void Configure(EntityTypeBuilder<Damage> b)
    {
        b.ToTable("damages");
        b.HasKey(d => d.Id);
        b.Property(d => d.Id).ValueGeneratedNever();
        b.Property(d => d.Zone).HasConversion<string>().HasMaxLength(20);
        b.Property(d => d.Component).HasConversion<string>().HasMaxLength(30);
        b.Property(d => d.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(d => d.Description).HasMaxLength(500);
        b.Property<List<string>>("_photos").HasColumnName("Photos").AsJson();
        b.Ignore(d => d.Photos);
    }
}

internal sealed class DamageCaseConfiguration : IEntityTypeConfiguration<DamageCase>
{
    public void Configure(EntityTypeBuilder<DamageCase> b)
    {
        b.Aggregate("damage_cases");
        b.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(c => c.Description).HasMaxLength(700);
        b.Property(c => c.Currency).HasMaxLength(3);
        b.Property(c => c.SuggestedCost).Money();
        b.Property(c => c.EstimatedCost).Money();
        b.Property(c => c.EstimatedPartsCost).Money();
        b.Property(c => c.EstimatedLaborCost).Money();
        b.Property(c => c.ApprovedAmount).Money();
        b.Property(c => c.ClientCharge).Money();
        b.Property(c => c.EstimateNote).HasMaxLength(1000);
        b.Property(c => c.WaiveReason).HasMaxLength(500);
        b.Ignore(c => c.IsDecided);
        b.HasIndex(c => c.DamageId).IsUnique(); // one case per damage
        b.HasIndex(c => c.InspectionId);
        b.HasIndex(c => new { c.PartnerId, c.Status });
    }
}

internal sealed class DamageRateCardConfiguration : IEntityTypeConfiguration<DamageRateCard>
{
    public void Configure(EntityTypeBuilder<DamageRateCard> b)
    {
        b.Aggregate("damage_rate_cards");
        b.Property(r => r.Currency).HasMaxLength(3);
        b.Property(r => r.BaseCosts).AsJson();
        b.Property(r => r.ComponentFactors).AsJson();
        b.Property(r => r.SeverityFactors).AsJson();
        b.HasIndex(r => r.PartnerId).IsUnique();
    }
}
