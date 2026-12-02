using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Pricing.Infrastructure.Persistence;

/// <summary>Pricing module DbContext. Owns the "pricing" schema only.</summary>
public sealed class PricingDbContext(
    DbContextOptions<PricingDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "pricing";

    public DbSet<Tariff> Tariffs => Set<Tariff>();

    public DbSet<PricingPolicy> Policies => Set<PricingPolicy>();

    public DbSet<Season> Seasons => Set<Season>();

    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();

    public DbSet<ExtraOption> Extras => Set<ExtraOption>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PricingDbContext).Assembly);
    }
}

internal static class PricingColumns
{
    public static PropertyBuilder<decimal> AsMoney(this PropertyBuilder<decimal> property) => property.HasPrecision(12, 2);

    public static PropertyBuilder<decimal> AsPercent(this PropertyBuilder<decimal> property) => property.HasPrecision(5, 2);

    public static void CommonAggregate<T>(this EntityTypeBuilder<T> builder, string table) where T : Shared.Domain.AggregateRoot
    {
        builder.ToTable(table);
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property<uint>("Version").IsRowVersion();
        builder.Ignore(e => e.DomainEvents);
    }
}

internal sealed class TariffConfiguration : IEntityTypeConfiguration<Tariff>
{
    public void Configure(EntityTypeBuilder<Tariff> builder)
    {
        builder.CommonAggregate("tariffs");
        builder.Property(t => t.VehicleClass).HasConversion<string>().HasMaxLength(20);
        builder.Property(t => t.HourlyRate).AsMoney();
        builder.Property(t => t.DailyRate).AsMoney();
        builder.Property(t => t.DepositAmount).AsMoney();

        // One class tariff per partner + class, one vehicle tariff per vehicle.
        builder.HasIndex(t => new { t.PartnerId, t.VehicleClass }).IsUnique().HasFilter("\"VehicleId\" IS NULL");
        builder.HasIndex(t => new { t.PartnerId, t.VehicleId }).IsUnique().HasFilter("\"VehicleId\" IS NOT NULL");
    }
}

internal sealed class PricingPolicyConfiguration : IEntityTypeConfiguration<PricingPolicy>
{
    public void Configure(EntityTypeBuilder<PricingPolicy> builder)
    {
        builder.CommonAggregate("policies");
        builder.Property(p => p.Currency).HasMaxLength(3).IsRequired();
        builder.Property(p => p.WeekendSurchargePercent).AsPercent();
        builder.Property(p => p.CorporateDiscountPercent).AsPercent();
        builder.Property(p => p.BronzeDiscountPercent).AsPercent();
        builder.Property(p => p.SilverDiscountPercent).AsPercent();
        builder.Property(p => p.GoldDiscountPercent).AsPercent();

        builder.OwnsMany(p => p.DurationTiers, tiers =>
        {
            tiers.ToJson("duration_tiers");
            tiers.Property(t => t.Percent).HasPrecision(5, 2);
        });
        builder.Navigation(p => p.DurationTiers).HasField("_durationTiers").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(p => p.PartnerId).IsUnique();
    }
}

internal sealed class SeasonConfiguration : IEntityTypeConfiguration<Season>
{
    public void Configure(EntityTypeBuilder<Season> builder)
    {
        builder.CommonAggregate("seasons");
        builder.Property(s => s.Name).HasMaxLength(100).IsRequired();
        builder.Property(s => s.Percent).AsPercent();
        builder.HasIndex(s => new { s.PartnerId, s.StartDate, s.EndDate });
    }
}

internal sealed class PromoCodeConfiguration : IEntityTypeConfiguration<PromoCode>
{
    public void Configure(EntityTypeBuilder<PromoCode> builder)
    {
        builder.CommonAggregate("promo_codes");
        builder.Property(p => p.Code).HasMaxLength(40).IsRequired();
        builder.Property(p => p.DiscountType).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Value).AsMoney();
        builder.HasIndex(p => new { p.PartnerId, p.Code }).IsUnique();
    }
}

internal sealed class ExtraOptionConfiguration : IEntityTypeConfiguration<ExtraOption>
{
    public void Configure(EntityTypeBuilder<ExtraOption> builder)
    {
        builder.CommonAggregate("extras");
        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(30);
        builder.Property(e => e.Name).HasMaxLength(100).IsRequired();
        builder.Property(e => e.PriceType).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Price).AsMoney();
        builder.HasIndex(e => new { e.PartnerId, e.Type }).IsUnique();
    }
}
