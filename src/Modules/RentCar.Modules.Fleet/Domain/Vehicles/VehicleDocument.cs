using RentCar.Shared.Domain;

namespace RentCar.Modules.Fleet.Domain.Vehicles;

/// <summary>Insurance / inspection document of a vehicle: RCA, CASCO, ITP or vignette.</summary>
public sealed class VehicleDocument : BaseEntity
{
    private VehicleDocument()
    {
        // EF Core
    }

    internal VehicleDocument(Guid vehicleId, VehicleDocumentType type, string number, DateOnly validFrom, DateOnly expiresOn)
    {
        VehicleId = vehicleId;
        Type = type;
        Number = number;
        ValidFrom = validFrom;
        ExpiresOn = expiresOn;
    }

    public Guid VehicleId { get; private set; }

    public VehicleDocumentType Type { get; private set; }

    /// <summary>Policy / certificate number.</summary>
    public string Number { get; private set; } = null!;

    public DateOnly ValidFrom { get; private set; }

    public DateOnly ExpiresOn { get; private set; }

    public bool IsValidOn(DateOnly date) => ValidFrom <= date && date <= ExpiresOn;

    public bool IsExpiredOn(DateOnly date) => date > ExpiresOn;

    public int DaysUntilExpiry(DateOnly today) => ExpiresOn.DayNumber - today.DayNumber;
}
