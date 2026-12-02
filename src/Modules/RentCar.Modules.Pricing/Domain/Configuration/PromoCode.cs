using RentCar.Modules.Pricing.Domain.Calculation;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Pricing.Domain.Configuration;

public enum PromoDiscountType
{
    Percent,
    FixedAmount
}

/// <summary>Promotional code of a company: percent or fixed amount, validity period, optional usage limit.</summary>
public sealed class PromoCode : AggregateRoot
{
    private PromoCode()
    {
        // EF Core
    }

    private PromoCode(Guid partnerId) => PartnerId = partnerId;

    public Guid PartnerId { get; private set; }

    /// <summary>Stored upper-case; matching is case-insensitive.</summary>
    public string Code { get; private set; } = null!;

    public PromoDiscountType DiscountType { get; private set; }

    /// <summary>Percent (0–100) or amount, depending on <see cref="DiscountType"/>.</summary>
    public decimal Value { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    /// <summary>Inclusive.</summary>
    public DateOnly ValidTo { get; private set; }

    /// <summary>Null = unlimited.</summary>
    public int? MaxUses { get; private set; }

    public int UsedCount { get; private set; }

    public bool IsActive { get; private set; }

    public static string Normalize(string code) => code.Trim().ToUpperInvariant();

    public static PromoCode Create(Guid partnerId, string code, PromoDiscountType type, decimal value, DateOnly validFrom, DateOnly validTo, int? maxUses, bool isActive)
    {
        var promo = new PromoCode(partnerId);
        promo.Update(code, type, value, validFrom, validTo, maxUses, isActive);
        return promo;
    }

    public void Update(string code, PromoDiscountType type, decimal value, DateOnly validFrom, DateOnly validTo, int? maxUses, bool isActive)
    {
        Code = Normalize(code);
        DiscountType = type;
        Value = Money.Round(value);
        ValidFrom = validFrom;
        ValidTo = validTo;
        MaxUses = maxUses;
        IsActive = isActive;
    }

    /// <summary>Checks that the code can be used on <paramref name="today"/>.</summary>
    public Result EnsureUsable(DateOnly today)
    {
        if (!IsActive)
        {
            return PricingErrors.PromoInactive(Code);
        }

        if (today < ValidFrom)
        {
            return PricingErrors.PromoNotYetValid(Code, ValidFrom);
        }

        if (today > ValidTo)
        {
            return PricingErrors.PromoExpired(Code, ValidTo);
        }

        if (MaxUses is { } max && UsedCount >= max)
        {
            return PricingErrors.PromoExhausted(Code);
        }

        return Result.Success();
    }

    /// <summary>Discount for a subtotal, never more than the subtotal itself.</summary>
    public decimal DiscountFor(decimal subtotal)
    {
        var discount = DiscountType == PromoDiscountType.Percent ? Money.Percent(subtotal, Value) : Value;
        return Math.Min(Money.Round(discount), Math.Max(subtotal, 0m));
    }

    /// <summary>Consumes one use (called by Booking when a reservation is paid).</summary>
    public Result RegisterUse(DateOnly today)
    {
        var usable = EnsureUsable(today);
        if (usable.IsFailure)
        {
            return usable;
        }

        UsedCount++;
        return Result.Success();
    }
}
