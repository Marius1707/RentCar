using RentCar.Shared.Results;

namespace RentCar.Shared.Contracts;

public sealed record RentalExtraSelection(ExtraType Type, int Quantity = 1);

/// <summary>Price request from another module, with verified customer data.</summary>
public sealed record PriceQuoteQuery(
    Guid PartnerId,
    Guid VehicleId,
    DateTime PickupAt,
    DateTime ReturnAt,
    IReadOnlyList<RentalExtraSelection> Extras,
    string? PromoCode,
    DateOnly? DriverDateOfBirth,
    LoyaltyTier LoyaltyTier = LoyaltyTier.None,
    bool IsCorporate = false);

/// <param name="Code">For an extra line: the <see cref="ExtraType"/> name.</param>
public sealed record PriceQuoteLine(string Kind, string Description, decimal Amount, string? Code = null);

/// <param name="Total">Amount to pay for the rental (extras and promo included, deposit excluded).</param>
public sealed record PriceQuoteResult(
    string Currency,
    decimal Total,
    decimal Deposit,
    decimal PromoDiscount,
    string Strategy,
    IReadOnlyList<PriceQuoteLine> Lines);

/// <summary>Pricing seen from other modules. Implemented by Pricing.</summary>
public interface IPriceQuoteProvider
{
    Task<Result<PriceQuoteResult>> QuoteAsync(PriceQuoteQuery query, CancellationToken cancellationToken = default);

    /// <summary>Consumes one use of a promo code (when a reservation is paid).</summary>
    Task<Result> RegisterPromoCodeUseAsync(Guid partnerId, string promoCode, CancellationToken cancellationToken = default);
}
