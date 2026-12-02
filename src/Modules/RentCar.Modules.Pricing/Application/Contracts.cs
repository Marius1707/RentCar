using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Modules.Pricing.Domain.Configuration;

namespace RentCar.Modules.Pricing.Application;

// ---- Quote ----

public sealed record QuoteExtraRequest(ExtraType Type, int Quantity = 1);

/// <summary>
/// Customer data used for pricing. On the public endpoint this is self-declared (it is only an estimate);
/// Booking passes verified data from Identity when the reservation is created.
/// </summary>
public sealed record QuoteCustomerRequest(DateOnly? DateOfBirth, LoyaltyTier LoyaltyTier = LoyaltyTier.None, bool IsCorporate = false);

public sealed record PriceQuoteRequest(
    Guid PartnerId,
    Guid? VehicleId,
    VehicleClass? VehicleClass,
    DateTime PickupAt,
    DateTime ReturnAt,
    IReadOnlyList<QuoteExtraRequest>? Extras,
    string? PromoCode,
    QuoteCustomerRequest? Customer);

public sealed record PriceLineDto(PriceLineKind Kind, string Description, decimal Amount, ExtraType? Extra = null);

public sealed record PriceQuoteDto(
    Guid PartnerId,
    Guid? VehicleId,
    VehicleClass VehicleClass,
    DateTime PickupAt,
    DateTime ReturnAt,
    string Strategy,
    string Currency,
    int ChargedDays,
    int? ChargedHours,
    IReadOnlyList<PriceLineDto> Breakdown,
    decimal RentalPrice,
    decimal ExtrasTotal,
    decimal Subtotal,
    decimal PromoDiscount,
    decimal Total,
    decimal Deposit,
    bool YoungDriverFeeApplied);

// ---- Configuration ----

public sealed record TariffRequest(VehicleClass VehicleClass, Guid? VehicleId, decimal HourlyRate, decimal DailyRate, decimal DepositAmount, bool IsActive = true);

public sealed record TariffDto(Guid Id, Guid PartnerId, VehicleClass VehicleClass, Guid? VehicleId, decimal HourlyRate, decimal DailyRate, decimal DepositAmount, bool IsActive);

public sealed record DurationTierDto(int MinDays, decimal Percent);

public sealed record PricingPolicyRequest(
    string Currency,
    IReadOnlyList<DurationTierDto> DurationTiers,
    decimal WeekendSurchargePercent,
    decimal CorporateDiscountPercent,
    decimal BronzeDiscountPercent,
    decimal SilverDiscountPercent,
    decimal GoldDiscountPercent,
    int YoungDriverMaxAge);

public sealed record PricingPolicyDto(
    Guid PartnerId,
    bool IsDefault,
    string Currency,
    IReadOnlyList<DurationTierDto> DurationTiers,
    decimal WeekendSurchargePercent,
    decimal CorporateDiscountPercent,
    decimal BronzeDiscountPercent,
    decimal SilverDiscountPercent,
    decimal GoldDiscountPercent,
    int YoungDriverMaxAge);

public sealed record SeasonRequest(string Name, DateOnly StartDate, DateOnly EndDate, decimal Percent);

public sealed record SeasonDto(Guid Id, Guid PartnerId, string Name, DateOnly StartDate, DateOnly EndDate, decimal Percent);

public sealed record PromoCodeRequest(string Code, PromoDiscountType DiscountType, decimal Value, DateOnly ValidFrom, DateOnly ValidTo, int? MaxUses, bool IsActive = true);

public sealed record PromoCodeDto(Guid Id, Guid PartnerId, string Code, PromoDiscountType DiscountType, decimal Value, DateOnly ValidFrom, DateOnly ValidTo, int? MaxUses, int UsedCount, bool IsActive);

public sealed record ExtraOptionRequest(ExtraType Type, string Name, ExtraPriceType PriceType, decimal Price, bool IsActive = true);

public sealed record ExtraOptionDto(Guid Id, Guid PartnerId, ExtraType Type, string Name, ExtraPriceType PriceType, decimal Price, bool IsActive);

internal static class PricingMappings
{
    public static TariffDto ToDto(this Tariff t) =>
        new(t.Id, t.PartnerId, t.VehicleClass, t.VehicleId, t.HourlyRate, t.DailyRate, t.DepositAmount, t.IsActive);

    public static PricingPolicyDto ToDto(this PricingPolicy p, bool isDefault) => new(
        p.PartnerId,
        isDefault,
        p.Currency,
        p.DurationTiers.Select(t => new DurationTierDto(t.MinDays, t.Percent)).ToList(),
        p.WeekendSurchargePercent,
        p.CorporateDiscountPercent,
        p.BronzeDiscountPercent,
        p.SilverDiscountPercent,
        p.GoldDiscountPercent,
        p.YoungDriverMaxAge);

    public static SeasonDto ToDto(this Season s) => new(s.Id, s.PartnerId, s.Name, s.StartDate, s.EndDate, s.Percent);

    public static PromoCodeDto ToDto(this PromoCode p) =>
        new(p.Id, p.PartnerId, p.Code, p.DiscountType, p.Value, p.ValidFrom, p.ValidTo, p.MaxUses, p.UsedCount, p.IsActive);

    public static ExtraOptionDto ToDto(this ExtraOption e) => new(e.Id, e.PartnerId, e.Type, e.Name, e.PriceType, e.Price, e.IsActive);
}
