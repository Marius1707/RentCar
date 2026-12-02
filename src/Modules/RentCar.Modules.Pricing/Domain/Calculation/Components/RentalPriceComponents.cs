using RentCar.Modules.Pricing.Domain.Configuration;

namespace RentCar.Modules.Pricing.Domain.Calculation.Components;

/// <summary>
/// DECORATOR pattern (spec §12, #7). A rental price that can be wrapped by any number of extras:
/// <c>new Gps(new ChildSeat(new BaseRentalPrice(...)))</c>. Each decorator adds its own amount and
/// its own breakdown line on top of whatever it wraps.
/// </summary>
public interface IRentalPriceComponent
{
    decimal GetPrice();

    IReadOnlyList<PriceLine> GetBreakdown();
}

/// <summary>The core component: the rental price computed by a pricing strategy.</summary>
public sealed class BaseRentalPrice(PriceResult rental) : IRentalPriceComponent
{
    public decimal GetPrice() => rental.Amount;

    public IReadOnlyList<PriceLine> GetBreakdown() => rental.Lines;
}

/// <summary>Price of one extra for a rental: per day (× days) or per rental, × quantity.</summary>
public sealed record ExtraCharge(string Name, ExtraPriceType PriceType, decimal UnitPrice, int Quantity, int Days)
{
    public static ExtraCharge From(ExtraOption option, int quantity, int days) =>
        new(option.Name, option.PriceType, option.Price, quantity, days);

    public decimal Amount => Money.Round(UnitPrice * Quantity * (PriceType == ExtraPriceType.PerDay ? Days : 1));

    public string Description
    {
        get
        {
            var quantity = Quantity > 1 ? $"{Quantity} × " : string.Empty;
            return PriceType == ExtraPriceType.PerDay
                ? $"{Name}: {quantity}{Days} {(Days == 1 ? "zi" : "zile")} × {Money.Format(UnitPrice)}"
                : $"{Name}: {quantity}{Money.Format(UnitPrice)} / închiriere";
        }
    }
}

/// <summary>Base decorator: delegates to the wrapped component and adds one extra.</summary>
public abstract class RentalExtraDecorator(IRentalPriceComponent inner, ExtraCharge charge) : IRentalPriceComponent
{
    public abstract ExtraType Type { get; }

    public ExtraCharge Charge => charge;

    public decimal GetPrice() => inner.GetPrice() + charge.Amount;

    public IReadOnlyList<PriceLine> GetBreakdown() =>
        [.. inner.GetBreakdown(), new PriceLine(PriceLineKind.Extra, charge.Description, charge.Amount, Type)];
}

public sealed class ChildSeat(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.ChildSeat;
}

public sealed class Gps(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.Gps;
}

public sealed class AdditionalDriver(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.AdditionalDriver;
}

/// <summary>Extended insurance without deductible.</summary>
public sealed class FullInsurance(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.FullInsurance;
}

public sealed class UnlimitedKm(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.UnlimitedKm;
}

/// <summary>Return at another location of the same company.</summary>
public sealed class OneWayDropOff(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.OneWayDropOff;
}

/// <summary>Delivery and pick-up at an address.</summary>
public sealed class AddressDelivery(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.AddressDelivery;
}

/// <summary>Winter tyres or snow chains.</summary>
public sealed class WinterEquipment(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.WinterEquipment;
}

/// <summary>Roof box or ski rack.</summary>
public sealed class RoofRack(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.RoofRack;
}

public sealed class WifiHotspot(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.WifiHotspot;
}

/// <summary>Permit to leave the country (e.g. Moldova ↔ Romania).</summary>
public sealed class CrossBorderPermit(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.CrossBorderPermit;
}

/// <summary>Mandatory fee for drivers under the age limit (default 25). Added automatically, never requested.</summary>
public sealed class YoungDriverFee(IRentalPriceComponent inner, ExtraCharge charge) : RentalExtraDecorator(inner, charge)
{
    public override ExtraType Type => ExtraType.YoungDriverFee;
}

/// <summary>Creates the decorator for an extra chosen at runtime.</summary>
public static class RentalExtras
{
    public static IRentalPriceComponent Wrap(IRentalPriceComponent inner, ExtraType type, ExtraCharge charge) => type switch
    {
        ExtraType.ChildSeat => new ChildSeat(inner, charge),
        ExtraType.Gps => new Gps(inner, charge),
        ExtraType.AdditionalDriver => new AdditionalDriver(inner, charge),
        ExtraType.FullInsurance => new FullInsurance(inner, charge),
        ExtraType.UnlimitedKm => new UnlimitedKm(inner, charge),
        ExtraType.OneWayDropOff => new OneWayDropOff(inner, charge),
        ExtraType.AddressDelivery => new AddressDelivery(inner, charge),
        ExtraType.WinterEquipment => new WinterEquipment(inner, charge),
        ExtraType.RoofRack => new RoofRack(inner, charge),
        ExtraType.WifiHotspot => new WifiHotspot(inner, charge),
        ExtraType.CrossBorderPermit => new CrossBorderPermit(inner, charge),
        ExtraType.YoungDriverFee => new YoungDriverFee(inner, charge),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown extra.")
    };
}
