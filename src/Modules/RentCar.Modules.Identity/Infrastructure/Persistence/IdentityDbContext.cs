using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Identity.Infrastructure.Persistence;

/// <summary>Identity module DbContext. Owns the "identity" schema only.</summary>
public sealed class IdentityDbContext(
    DbContextOptions<IdentityDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "identity";

    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<CorporateAccount> CorporateAccounts => Set<CorporateAccount>();

    public DbSet<LoyaltyTransaction> LoyaltyTransactions => Set<LoyaltyTransaction>();

    public DbSet<Domain.Admin.AdminAuditEntry> AdminAudit => Set<Domain.Admin.AdminAuditEntry>();

    public DbSet<Domain.Admin.PrivacyRequest> PrivacyRequests => Set<Domain.Admin.PrivacyRequest>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);
    }
}

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");

        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever();

        builder.Property(u => u.Email).HasMaxLength(254).IsRequired();
        builder.Property(u => u.PreferredLanguage).HasMaxLength(5).HasDefaultValue("ro");
        builder.Property(u => u.PasswordHash).HasMaxLength(500).IsRequired();
        builder.Property(u => u.FirstName).HasMaxLength(100).IsRequired();
        builder.Property(u => u.LastName).HasMaxLength(100).IsRequired();
        builder.Property(u => u.Role).HasConversion<string>().HasMaxLength(20);

        builder.OwnsOne(u => u.ClientProfile, profile =>
        {
            profile.ToTable("client_profiles");
            profile.WithOwner().HasForeignKey("UserId");
            profile.Property(p => p.Phone).HasMaxLength(30).IsRequired();
            profile.Property(p => p.Idnp).HasMaxLength(13).IsRequired();
            profile.Property(p => p.LicenseNumber).HasMaxLength(30).IsRequired();
            profile.Property(p => p.LicenseCategory).HasMaxLength(30).IsRequired();
            profile.Property(p => p.VerificationStatus).HasConversion<string>().HasMaxLength(20);
            profile.Property(p => p.VerificationNote).HasMaxLength(500);
            profile.Property(p => p.BlacklistReason).HasMaxLength(500);
            profile.Property(p => p.LoyaltyTier).HasConversion<string>().HasMaxLength(10);
            profile.HasIndex(p => p.Idnp).IsUnique();
            profile.HasIndex(p => p.CorporateAccountId);
            profile.HasIndex(p => p.VerificationStatus);
        });

        builder.HasMany(u => u.RefreshTokens)
            .WithOne()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(u => u.RefreshTokens).HasField("_refreshTokens").UsePropertyAccessMode(PropertyAccessMode.Field);

        // Sign-in security
        builder.Property(u => u.TwoFactorSecret).HasMaxLength(1000);
        builder.Property(u => u.PendingTwoFactorSecret).HasMaxLength(1000);
        builder.Property(u => u.RecoveryCodeHashes).HasColumnType("text[]");
        builder.Ignore(u => u.IsAnonymized);

        // Privacy: consents (append-only history) and identity document photos
        builder.OwnsMany(u => u.Consents, consent =>
        {
            consent.ToTable("consents");
            consent.WithOwner().HasForeignKey("UserId");
            consent.HasKey(c => c.Id);
            consent.Property(c => c.Id).ValueGeneratedNever();
            consent.Property(c => c.Type).HasConversion<string>().HasMaxLength(30);
            consent.Property(c => c.Version).HasMaxLength(20).IsRequired();
            consent.Property(c => c.IpAddress).HasMaxLength(64);
        });
        builder.Navigation(u => u.Consents).HasField("_consents").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.OwnsMany(u => u.DocumentPhotos, photo =>
        {
            photo.ToTable("document_photos");
            photo.WithOwner().HasForeignKey("UserId");
            photo.HasKey(p => p.Id);
            photo.Property(p => p.Id).ValueGeneratedNever();
            photo.Property(p => p.Kind).HasConversion<string>().HasMaxLength(30);
            photo.Property(p => p.StorageKey).HasMaxLength(300).IsRequired();
            photo.Property(p => p.ContentType).HasMaxLength(50).IsRequired();
        });
        builder.Navigation(u => u.DocumentPhotos).HasField("_documentPhotos").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Property<uint>("Version").IsRowVersion();
        builder.Ignore(u => u.DomainEvents);

        builder.HasIndex(u => u.Email).IsUnique();
        builder.HasIndex(u => u.PartnerId);
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
        builder.Property(t => t.ReplacedByTokenHash).HasMaxLength(64);

        builder.HasIndex(t => t.TokenHash).IsUnique();
    }
}
