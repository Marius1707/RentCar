using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Signing;
using RentCar.Modules.Contracts.Domain.Templates;
using RentCar.Modules.Contracts.Domain.Versioning;
using RentCar.Shared.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Infrastructure;

namespace RentCar.Modules.Contracts.Infrastructure.Persistence;

/// <summary>Contracts module DbContext. Owns the "contracts" schema only.</summary>
public sealed class ContractsDbContext(
    DbContextOptions<ContractsDbContext> options,
    IDomainEventDispatcher domainEventDispatcher,
    TimeProvider timeProvider) : ModuleDbContext(options, domainEventDispatcher, timeProvider)
{
    public const string Schema = "contracts";

    public DbSet<RentalContract> Contracts => Set<RentalContract>();

    public DbSet<ContractSignature> Signatures => Set<ContractSignature>();

    public DbSet<ContractAddendum> Addenda => Set<ContractAddendum>();

    public DbSet<ContractMemento> Versions => Set<ContractMemento>();

    public DbSet<ContractSequence> Sequences => Set<ContractSequence>();

    public DbSet<ContractTemplate> Templates => Set<ContractTemplate>();

    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();

    public DbSet<DocumentSignature> DocumentSignatures => Set<DocumentSignature>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ContractsDbContext).Assembly);
    }
}

internal static class ContractsMapping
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

    public static PropertyBuilder<string> Hash(this PropertyBuilder<string> property) => property.HasMaxLength(64).IsFixedLength(false);

    /// <summary>An immutable value (record, list of records) stored as jsonb.</summary>
    public static PropertyBuilder<T> AsJson<T>(this PropertyBuilder<T> property) where T : class =>
        property
            .HasConversion(
                value => Serialize(value),
                json => Deserialize<T>(json),
                new ValueComparer<T>(
                    (a, b) => Serialize(a) == Serialize(b),
                    value => Serialize(value).GetHashCode(),
                    value => Deserialize<T>(Serialize(value))))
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

internal sealed class RentalContractConfiguration : IEntityTypeConfiguration<RentalContract>
{
    public void Configure(EntityTypeBuilder<RentalContract> b)
    {
        b.Aggregate("contracts");
        b.Property(c => c.Number).HasMaxLength(40).IsRequired();
        b.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(c => c.RequiredSignatures).HasConversion<string>().HasMaxLength(60);
        b.Property(c => c.Terms).AsJson();
        b.Property(c => c.ContentHash).Hash();
        b.Property(c => c.VoidReason).HasMaxLength(300);
        b.Ignore(c => c.HasUnsignedAddenda);
        b.Ignore(c => c.NextAddendumSequence);
        b.Ignore(c => c.IsAwaitingSignature);
        b.Ignore(c => c.MissingSignatures);

        b.HasMany(c => c.Signatures).WithOne().HasForeignKey(s => s.ContractId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(c => c.Signatures).HasField("_signatures").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        b.HasMany(c => c.Addenda).WithOne().HasForeignKey(a => a.ContractId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(c => c.Addenda).HasField("_addenda").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        b.HasIndex(c => new { c.PartnerId, c.Number }).IsUnique();
        // One contract per confirmation — a second delivery of the same event cannot duplicate it.
        b.HasIndex(c => new { c.BookingId, c.SourceConfirmedAt }).IsUnique();
        // At most one contract in force per booking.
        b.HasIndex(c => c.BookingId).IsUnique().HasFilter("\"Status\" <> 'Voided'").HasDatabaseName("ux_contracts_booking_in_force");
        b.HasIndex(c => c.CustomerId);
    }
}

internal sealed class ContractSignatureConfiguration : IEntityTypeConfiguration<ContractSignature>
{
    public void Configure(EntityTypeBuilder<ContractSignature> b)
    {
        b.Entity("signatures");
        b.Property(s => s.Method).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.SignerName).HasMaxLength(200);
        b.Property(s => s.ContentHash).Hash();
        b.Property(s => s.IpAddress).HasMaxLength(64);
        b.Property(s => s.UserAgent).HasMaxLength(300);
        b.Property(s => s.ImageKey).HasMaxLength(300);
        b.Property(s => s.ImageSha256).HasMaxLength(64);
        // One signature of each kind per document version (NULL addendum = the contract itself).
        b.HasIndex(s => new { s.ContractId, s.AddendumId, s.Version, s.Method }).IsUnique().AreNullsDistinct(false);
    }
}

internal sealed class ContractAddendumConfiguration : IEntityTypeConfiguration<ContractAddendum>
{
    public void Configure(EntityTypeBuilder<ContractAddendum> b)
    {
        b.Entity("addenda");
        b.Property(a => a.Number).HasMaxLength(50);
        b.Property(a => a.Kind).HasConversion<string>().HasMaxLength(30);
        b.Property(a => a.Status).HasConversion<string>().HasMaxLength(30);
        b.Property(a => a.Title).HasMaxLength(200);
        b.Property(a => a.Description).HasMaxLength(1000);
        b.Property(a => a.Changes).AsJson();
        b.Property(a => a.PriceChange).Money();
        b.Property(a => a.Currency).HasMaxLength(3);
        b.Property(a => a.RequiredSignatures).HasConversion<string>().HasMaxLength(60);
        b.Property(a => a.SourceKey).HasMaxLength(100);
        b.Property(a => a.ContentHash).Hash();
        b.HasIndex(a => new { a.ContractId, a.SourceKey }).IsUnique();
        b.HasIndex(a => new { a.ContractId, a.Sequence }).IsUnique();
    }
}

internal sealed class ContractMementoConfiguration : IEntityTypeConfiguration<ContractMemento>
{
    public void Configure(EntityTypeBuilder<ContractMemento> b)
    {
        b.Entity("contract_versions");
        b.Property(m => m.Terms).AsJson();
        b.Property(m => m.ContentHash).Hash();
        b.Property(m => m.Reason).HasMaxLength(300);
        b.HasIndex(m => new { m.ContractId, m.Version }).IsUnique();
    }
}

internal sealed class ContractSequenceConfiguration : IEntityTypeConfiguration<ContractSequence>
{
    public void Configure(EntityTypeBuilder<ContractSequence> b)
    {
        b.Aggregate("contract_sequences");
        b.HasIndex(s => new { s.PartnerId, s.Year }).IsUnique();
    }
}

internal sealed class ContractTemplateConfiguration : IEntityTypeConfiguration<ContractTemplate>
{
    public void Configure(EntityTypeBuilder<ContractTemplate> b)
    {
        b.Aggregate("templates");
        b.Property(t => t.Title).HasMaxLength(200);
        b.Property(t => t.Body).HasMaxLength(20_000);
        b.Property(t => t.CorporateClause).HasMaxLength(5_000);
        b.HasIndex(t => t.PartnerId).IsUnique();
    }
}

internal sealed class OtpChallengeConfiguration : IEntityTypeConfiguration<OtpChallenge>
{
    public void Configure(EntityTypeBuilder<OtpChallenge> b)
    {
        b.Aggregate("otp_challenges");
        b.Property(o => o.Channel).HasConversion<string>().HasMaxLength(10);
        b.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.MaskedDestination).HasMaxLength(100);
        b.Property(o => o.ContentHash).Hash();
        b.Property(o => o.CodeHash).Hash();
        b.Ignore(o => o.AttemptsLeft);
        b.HasIndex(o => new { o.ContractId, o.Status });
        b.HasIndex(o => new { o.ContractId, o.IssuedAt }); // rate limit of code requests
        b.Property(o => o.DocumentType).HasMaxLength(50);
        b.HasIndex(o => new { o.DocumentType, o.DocumentId, o.IssuedAt });
    }
}

internal sealed class DocumentSignatureConfiguration : IEntityTypeConfiguration<DocumentSignature>
{
    public void Configure(EntityTypeBuilder<DocumentSignature> b)
    {
        b.Aggregate("document_signatures");
        b.Property(s => s.DocumentType).HasMaxLength(50);
        b.Property(s => s.Method).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.SignerName).HasMaxLength(200);
        b.Property(s => s.ContentHash).HasMaxLength(64);
        b.Property(s => s.IpAddress).HasMaxLength(64);
        b.Property(s => s.UserAgent).HasMaxLength(300);
        b.Property(s => s.ImageKey).HasMaxLength(300);
        b.Property(s => s.ImageSha256).HasMaxLength(64);
        // One signature of each kind per document content.
        b.HasIndex(s => new { s.DocumentType, s.DocumentId, s.ContentHash, s.Method }).IsUnique();
    }
}
