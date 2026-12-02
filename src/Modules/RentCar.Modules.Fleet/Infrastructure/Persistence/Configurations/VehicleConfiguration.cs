using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Fleet.Domain.Vehicles;

namespace RentCar.Modules.Fleet.Infrastructure.Persistence.Configurations;

internal sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.ToTable("vehicles");

        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).ValueGeneratedNever();

        builder.Property(v => v.Vin).HasMaxLength(17).IsRequired();
        builder.Property(v => v.RegistrationNumber).HasMaxLength(15).IsRequired();
        builder.Property(v => v.Make).HasMaxLength(100).IsRequired();
        builder.Property(v => v.Model).HasMaxLength(100).IsRequired();
        builder.Property(v => v.Color).HasMaxLength(50).IsRequired();

        builder.Property(v => v.FuelType).HasConversion<string>().HasMaxLength(20);
        builder.Property(v => v.Transmission).HasConversion<string>().HasMaxLength(20);
        builder.Property(v => v.Class).HasConversion<string>().HasMaxLength(20);
        builder.Property(v => v.Status).HasConversion<string>().HasMaxLength(30);

        // text[] columns
        builder.PrimitiveCollection(v => v.Photos).HasField("_photos").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.PrimitiveCollection(v => v.Features).HasField("_features").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(v => v.Documents)
            .WithOne()
            .HasForeignKey(d => d.VehicleId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(v => v.Documents).HasField("_documents").UsePropertyAccessMode(PropertyAccessMode.Field);

        // Optimistic concurrency on PostgreSQL's xmin system column.
        builder.Property<uint>("Version").IsRowVersion();

        builder.Ignore(v => v.State);
        builder.Ignore(v => v.DomainEvents);

        builder.HasIndex(v => v.Vin).IsUnique();
        builder.HasIndex(v => v.RegistrationNumber).IsUnique();
        builder.HasIndex(v => v.PartnerId);
        builder.HasIndex(v => v.CurrentLocationId);
        builder.HasIndex(v => new { v.Status, v.Class });
    }
}
