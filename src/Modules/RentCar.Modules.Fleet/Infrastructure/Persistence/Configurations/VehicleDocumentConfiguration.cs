using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Fleet.Domain.Vehicles;

namespace RentCar.Modules.Fleet.Infrastructure.Persistence.Configurations;

internal sealed class VehicleDocumentConfiguration : IEntityTypeConfiguration<VehicleDocument>
{
    public void Configure(EntityTypeBuilder<VehicleDocument> builder)
    {
        builder.ToTable("vehicle_documents");

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();

        builder.Property(d => d.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.Number).HasMaxLength(50).IsRequired();

        builder.HasIndex(d => new { d.VehicleId, d.Type });
        builder.HasIndex(d => d.ExpiresOn); // expiry alerts scan by date
    }
}
