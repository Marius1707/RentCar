using RentCar.Shared.Domain;

namespace RentCar.Modules.Pricing.Domain.Configuration;

/// <summary>
/// Base rates of a company for a vehicle class, or for one specific vehicle when <see cref="VehicleId"/>
/// is set (the vehicle-specific tariff wins over the class tariff). Also holds the deposit (spec §4).
/// </summary>
public sealed class Tariff : AggregateRoot
{
    private Tariff()
    {
        // EF Core
    }

    private Tariff(Guid partnerId, VehicleClass vehicleClass, Guid? vehicleId)
    {
        PartnerId = partnerId;
        VehicleClass = vehicleClass;
        VehicleId = vehicleId;
    }

    public Guid PartnerId { get; private set; }

    public VehicleClass VehicleClass { get; private set; }

    /// <summary>Optional: tariff for one vehicle (Fleet), overriding the class tariff.</summary>
    public Guid? VehicleId { get; private set; }

    public decimal HourlyRate { get; private set; }

    public decimal DailyRate { get; private set; }

    /// <summary>Amount pre-authorised on the card at pickup.</summary>
    public decimal DepositAmount { get; private set; }

    public bool IsActive { get; private set; }

    public static Tariff Create(Guid partnerId, VehicleClass vehicleClass, Guid? vehicleId, decimal hourlyRate, decimal dailyRate, decimal deposit, bool isActive)
    {
        var tariff = new Tariff(partnerId, vehicleClass, vehicleId);
        tariff.Update(vehicleClass, hourlyRate, dailyRate, deposit, isActive);
        return tariff;
    }

    public void Update(VehicleClass vehicleClass, decimal hourlyRate, decimal dailyRate, decimal deposit, bool isActive)
    {
        VehicleClass = vehicleClass;
        HourlyRate = Calculation.Money.Round(hourlyRate);
        DailyRate = Calculation.Money.Round(dailyRate);
        DepositAmount = Calculation.Money.Round(deposit);
        IsActive = isActive;
    }
}
