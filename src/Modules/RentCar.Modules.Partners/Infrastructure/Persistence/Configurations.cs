using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Partners.Domain.Partners;

namespace RentCar.Modules.Partners.Infrastructure.Persistence;

internal sealed class PartnerConfiguration : IEntityTypeConfiguration<Partner>
{
    public void Configure(EntityTypeBuilder<Partner> builder)
    {
        builder.ToTable("partners");

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.Name).HasMaxLength(200).IsRequired();
        builder.Property(p => p.Idno).HasMaxLength(13).IsRequired();
        builder.Property(p => p.ContactEmail).HasMaxLength(254).IsRequired();
        builder.Property(p => p.ContactPhone).HasMaxLength(30).IsRequired();
        builder.Property(p => p.ContactPerson).HasMaxLength(200);
        builder.Property(p => p.Website).HasMaxLength(300);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.SuspensionReason).HasMaxLength(500);

        builder.HasMany(p => p.Locations)
            .WithOne()
            .HasForeignKey(l => l.PartnerId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Locations).HasField("_locations").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Property<uint>("Version").IsRowVersion();
        builder.Ignore(p => p.DomainEvents);

        builder.HasIndex(p => p.Idno).IsUnique();
        builder.HasIndex(p => p.Name);
    }
}

internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> builder)
    {
        builder.ToTable("locations");

        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();

        builder.Property(l => l.Name).HasMaxLength(200).IsRequired();
        builder.Property(l => l.Address).HasMaxLength(300).IsRequired();
        builder.Property(l => l.City).HasMaxLength(100).IsRequired();
        builder.Property(l => l.Country).HasMaxLength(2).IsRequired();
        builder.Property(l => l.Phone).HasMaxLength(30);

        // Opening hours stored as a jsonb array on the location row.
        builder.OwnsMany(l => l.OpeningHours, schedule => schedule.ToJson("opening_hours"));
        builder.Navigation(l => l.OpeningHours).HasField("_openingHours").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(l => l.City);
    }
}
