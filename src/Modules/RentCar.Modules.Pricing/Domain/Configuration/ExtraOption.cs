using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Shared.Domain;

namespace RentCar.Modules.Pricing.Domain.Configuration;

// ExtraType is shared vocabulary (Booking, Contracts use it too): RentCar.Shared.Contracts.

public enum ExtraPriceType
{
    PerDay,
    PerRental
}

/// <summary>An extra in a company's catalogue, with its price.</summary>
public sealed class ExtraOption : AggregateRoot
{
    private ExtraOption()
    {
        // EF Core
    }

    private ExtraOption(Guid partnerId, ExtraType type)
    {
        PartnerId = partnerId;
        Type = type;
    }

    public Guid PartnerId { get; private set; }

    public ExtraType Type { get; private set; }

    /// <summary>Display name, e.g. "Scaun copil (0–4 ani)".</summary>
    public string Name { get; private set; } = null!;

    public ExtraPriceType PriceType { get; private set; }

    public decimal Price { get; private set; }

    public bool IsActive { get; private set; }

    public static ExtraOption Create(Guid partnerId, ExtraType type, string name, ExtraPriceType priceType, decimal price, bool isActive)
    {
        var option = new ExtraOption(partnerId, type);
        option.Update(name, priceType, price, isActive);
        return option;
    }

    public void Update(string name, ExtraPriceType priceType, decimal price, bool isActive)
    {
        Name = name.Trim();
        PriceType = priceType;
        Price = Money.Round(price);
        IsActive = isActive;
    }
}
