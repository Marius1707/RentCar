using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Identity.Domain.Users;

namespace RentCar.Modules.Identity.Infrastructure.Persistence;

internal sealed class CorporateAccountConfiguration : IEntityTypeConfiguration<CorporateAccount>
{
    public void Configure(EntityTypeBuilder<CorporateAccount> builder)
    {
        builder.ToTable("corporate_accounts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.CompanyName).HasMaxLength(200).IsRequired();
        builder.Property(a => a.Idno).HasMaxLength(13).IsRequired();
        builder.Property(a => a.BillingEmail).HasMaxLength(254).IsRequired();
        builder.Property(a => a.BillingAddress).HasMaxLength(300);
        builder.Property(a => a.FrameworkContractNumber).HasMaxLength(50).IsRequired();
        builder.Property<uint>("Version").IsRowVersion();
        builder.Ignore(a => a.DomainEvents);
        builder.HasIndex(a => a.Idno).IsUnique();
    }
}

internal sealed class LoyaltyTransactionConfiguration : IEntityTypeConfiguration<LoyaltyTransaction>
{
    public void Configure(EntityTypeBuilder<LoyaltyTransaction> builder)
    {
        builder.ToTable("loyalty_transactions");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.HasIndex(t => t.BookingId).IsUnique(); // one award per booking, even if the event is delivered twice
        builder.HasIndex(t => t.UserId);
    }
}
