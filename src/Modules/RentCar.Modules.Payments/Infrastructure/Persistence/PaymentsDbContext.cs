using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Payments.Domain;
using RentCar.Modules.Payments.Domain.Invoicing;
using RentCar.Shared.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Payments.Infrastructure.Persistence;

/// <summary>Payments module DbContext. Owns the "payments" schema only.</summary>
public sealed class PaymentsDbContext(
    DbContextOptions<PaymentsDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "payments";

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<Deposit> Deposits => Set<Deposit>();

    public DbSet<Refund> Refunds => Set<Refund>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<InvoiceSequence> InvoiceSequences => Set<InvoiceSequence>();

    public DbSet<BillableItem> BillableItems => Set<BillableItem>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaymentsDbContext).Assembly);
    }
}

internal static class PaymentsMapping
{
    public static void Aggregate<T>(this EntityTypeBuilder<T> builder, string table) where T : AggregateRoot
    {
        builder.ToTable(table);
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property<uint>("Version").IsRowVersion();
        builder.Ignore(e => e.DomainEvents);
    }

    public static PropertyBuilder<decimal> Money(this PropertyBuilder<decimal> property) => property.HasPrecision(12, 2);
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.Aggregate("payments");
        b.Property(p => p.Amount).Money();
        b.Property(p => p.RefundedAmount).Money();
        b.Property(p => p.Currency).HasMaxLength(3);
        b.Property(p => p.Method).HasConversion<string>().HasMaxLength(20);
        b.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(p => p.Description).HasMaxLength(300);
        b.Property(p => p.ExternalReference).HasMaxLength(100);
        b.Property(p => p.Gateway).HasMaxLength(20);
        b.Property(p => p.CardToken).HasMaxLength(100);
        b.Property(p => p.FailureCode).HasMaxLength(50);
        b.Property(p => p.FailureMessage).HasMaxLength(300);
        b.Ignore(p => p.Refundable);
        b.HasIndex(p => p.BookingId);
        b.HasIndex(p => new { p.PartnerId, p.Status });
    }
}

internal sealed class DepositConfiguration : IEntityTypeConfiguration<Deposit>
{
    public void Configure(EntityTypeBuilder<Deposit> b)
    {
        b.Aggregate("deposits");
        b.Property(d => d.Amount).Money();
        b.Property(d => d.CapturedAmount).Money();
        b.Property(d => d.Currency).HasMaxLength(3);
        b.Property(d => d.Method).HasConversion<string>().HasMaxLength(20);
        b.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(d => d.ExternalReference).HasMaxLength(100);
        b.Property(d => d.Gateway).HasMaxLength(20);
        b.Ignore(d => d.Remaining);
        b.HasIndex(d => d.BookingId);
    }
}

internal sealed class RefundConfiguration : IEntityTypeConfiguration<Refund>
{
    public void Configure(EntityTypeBuilder<Refund> b)
    {
        b.Aggregate("refunds");
        b.Property(r => r.Amount).Money();
        b.Property(r => r.Currency).HasMaxLength(3);
        b.Property(r => r.Method).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.Reason).HasMaxLength(300);
        b.Property(r => r.ExternalReference).HasMaxLength(100);
        b.HasIndex(r => r.BookingId);
        b.HasIndex(r => new { r.PartnerId, r.Status });
    }
}

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> b)
    {
        b.Aggregate("invoices");
        b.Property(i => i.Number).HasMaxLength(40).IsRequired();
        b.Property(i => i.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(i => i.Currency).HasMaxLength(3);
        b.Property(i => i.VatRate).HasPrecision(5, 2);
        b.Property(i => i.TotalNet).Money();
        b.Property(i => i.TotalVat).Money();
        b.Property(i => i.TotalGross).Money();
        foreach (var text in new[] { nameof(Invoice.SellerName), nameof(Invoice.BuyerName), nameof(Invoice.SellerAddress), nameof(Invoice.BuyerAddress) })
        {
            b.Property<string>(text).HasMaxLength(300);
        }

        b.Property(i => i.SellerFiscalCode).HasMaxLength(20);
        b.Property(i => i.BuyerFiscalCode).HasMaxLength(20);
        b.Property(i => i.BuyerEmail).HasMaxLength(254);
        b.Property(i => i.Note).HasMaxLength(1000);

        b.OwnsMany(i => i.Lines, l =>
        {
            l.ToJson("lines");
            l.Property(x => x.Quantity).HasPrecision(12, 3);
            l.Property(x => x.UnitPrice).HasPrecision(12, 2);
            l.Property(x => x.NetAmount).HasPrecision(12, 2);
            l.Property(x => x.VatAmount).HasPrecision(12, 2);
            l.Property(x => x.GrossAmount).HasPrecision(12, 2);
        });
        b.Navigation(i => i.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);

        b.HasIndex(i => new { i.PartnerId, i.Number }).IsUnique();
        // One invoice of each type per booking — a second delivery of the same event cannot duplicate it.
        b.HasIndex(i => new { i.BookingId, i.Type }).IsUnique().HasFilter("\"BookingId\" IS NOT NULL AND \"Type\" <> 'LateDamage'");
        b.Property(i => i.SourceReference).HasMaxLength(80);
        b.HasIndex(i => i.SourceReference).IsUnique().HasFilter("\"SourceReference\" IS NOT NULL"); // one late-damage invoice per case
        b.HasIndex(i => new { i.PartnerId, i.CorporateAccountId, i.PeriodFrom }).IsUnique().HasFilter("\"Type\" = 'MonthlyB2B'");
        b.HasIndex(i => i.CustomerId);
    }
}

internal sealed class InvoiceSequenceConfiguration : IEntityTypeConfiguration<InvoiceSequence>
{
    public void Configure(EntityTypeBuilder<InvoiceSequence> b)
    {
        b.Aggregate("invoice_sequences");
        b.Property(s => s.Prefix).HasMaxLength(10);
        b.HasIndex(s => new { s.PartnerId, s.Year }).IsUnique();
    }
}

internal sealed class BillableItemConfiguration : IEntityTypeConfiguration<BillableItem>
{
    public void Configure(EntityTypeBuilder<BillableItem> b)
    {
        b.ToTable("billable_items");
        b.HasKey(i => i.Id);
        b.Property(i => i.Id).ValueGeneratedNever();
        b.Property(i => i.Source).HasMaxLength(20);
        b.Property(i => i.Description).HasMaxLength(300);
        b.Property(i => i.Amount).Money();
        b.Property(i => i.Currency).HasMaxLength(3);
        b.HasIndex(i => new { i.BookingId, i.Source, i.LineNo }).IsUnique();
        b.HasIndex(i => new { i.InvoiceId, i.OccurredAt });
    }
}
