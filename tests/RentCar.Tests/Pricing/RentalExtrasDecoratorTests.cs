using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Modules.Pricing.Domain.Calculation.Components;
using RentCar.Modules.Pricing.Domain.Configuration;

namespace RentCar.Tests.Pricing;

public sealed class RentalExtrasDecoratorTests
{
    private static readonly PriceResult Rental = new([new PriceLine(PriceLineKind.Base, "3 zile × 400.00", 1200m)]);

    private static ExtraCharge PerDay(string name, decimal price, int days = 3, int quantity = 1) =>
        new(name, ExtraPriceType.PerDay, price, quantity, days);

    private static ExtraCharge PerRental(string name, decimal price, int quantity = 1) =>
        new(name, ExtraPriceType.PerRental, price, quantity, Days: 3);

    [Fact]
    public void Base_price_alone_is_the_rental_price()
    {
        var price = new BaseRentalPrice(Rental);

        Assert.Equal(1200m, price.GetPrice());
        Assert.Single(price.GetBreakdown());
    }

    [Fact]
    public void Decorators_stack_and_each_adds_its_own_line()
    {
        // new Gps(new ChildSeat(new BaseRentalPrice(...)))
        IRentalPriceComponent price = new Gps(new ChildSeat(new BaseRentalPrice(Rental), PerDay("Scaun copil", 30m)), PerDay("GPS", 25m));

        Assert.Equal(1200m + 90m + 75m, price.GetPrice());
        var breakdown = price.GetBreakdown();
        Assert.Equal(3, breakdown.Count);
        Assert.Equal(["3 zile × 400.00", "Scaun copil: 3 zile × 30.00", "GPS: 3 zile × 25.00"], breakdown.Select(l => l.Description));
    }

    [Fact]
    public void Per_rental_extras_are_not_multiplied_by_days()
    {
        IRentalPriceComponent price = new OneWayDropOff(new BaseRentalPrice(Rental), PerRental("Predare în altă locație", 500m));

        Assert.Equal(1700m, price.GetPrice());
        Assert.Equal("Predare în altă locație: 500.00 / închiriere", price.GetBreakdown()[^1].Description);
    }

    [Fact]
    public void Quantity_multiplies_the_extra()
    {
        IRentalPriceComponent price = new ChildSeat(new BaseRentalPrice(Rental), PerDay("Scaun copil", 30m, quantity: 2));

        Assert.Equal(1380m, price.GetPrice());
        Assert.Equal("Scaun copil: 2 × 3 zile × 30.00", price.GetBreakdown()[^1].Description);
    }

    [Fact]
    public void All_twelve_extras_can_be_combined_and_the_price_equals_the_breakdown()
    {
        IRentalPriceComponent price = new BaseRentalPrice(Rental);
        foreach (var type in Enum.GetValues<ExtraType>())
        {
            price = RentalExtras.Wrap(price, type, PerDay(type.ToString(), 10m));
        }

        Assert.Equal(13, price.GetBreakdown().Count);
        Assert.Equal(1200m + 12 * 30m, price.GetPrice());
        Assert.Equal(price.GetBreakdown().Sum(l => l.Amount), price.GetPrice());
    }

    [Theory]
    [InlineData(ExtraType.ChildSeat, typeof(ChildSeat))]
    [InlineData(ExtraType.Gps, typeof(Gps))]
    [InlineData(ExtraType.AdditionalDriver, typeof(AdditionalDriver))]
    [InlineData(ExtraType.FullInsurance, typeof(FullInsurance))]
    [InlineData(ExtraType.UnlimitedKm, typeof(UnlimitedKm))]
    [InlineData(ExtraType.OneWayDropOff, typeof(OneWayDropOff))]
    [InlineData(ExtraType.AddressDelivery, typeof(AddressDelivery))]
    [InlineData(ExtraType.WinterEquipment, typeof(WinterEquipment))]
    [InlineData(ExtraType.RoofRack, typeof(RoofRack))]
    [InlineData(ExtraType.WifiHotspot, typeof(WifiHotspot))]
    [InlineData(ExtraType.CrossBorderPermit, typeof(CrossBorderPermit))]
    [InlineData(ExtraType.YoungDriverFee, typeof(YoungDriverFee))]
    public void Factory_creates_the_matching_decorator(ExtraType type, Type expected)
    {
        var decorator = RentalExtras.Wrap(new BaseRentalPrice(Rental), type, PerDay("x", 1m));

        Assert.IsType(expected, decorator);
        Assert.Equal(type, ((RentalExtraDecorator)decorator).Type);
    }

    [Fact]
    public void Order_of_decorators_changes_the_order_of_lines_but_not_the_price()
    {
        var a = new Gps(new FullInsurance(new BaseRentalPrice(Rental), PerDay("Asigurare", 120m)), PerDay("GPS", 25m));
        var b = new FullInsurance(new Gps(new BaseRentalPrice(Rental), PerDay("GPS", 25m)), PerDay("Asigurare", 120m));

        Assert.Equal(a.GetPrice(), b.GetPrice());
        Assert.NotEqual(a.GetBreakdown()[1].Description, b.GetBreakdown()[1].Description);
    }
}
