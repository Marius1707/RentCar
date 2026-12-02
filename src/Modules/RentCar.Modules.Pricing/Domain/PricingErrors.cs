using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Shared.Results;

namespace RentCar.Modules.Pricing.Domain;

public static class PricingErrors
{
    public static Error NotFound(string what, Guid id) =>
        Error.NotFound($"Pricing.{what}.NotFound", $"{what} '{id}' was not found.");

    public static Error PartnerNotFound(Guid partnerId) =>
        Error.NotFound("Pricing.Partner.NotFound", $"Partner '{partnerId}' was not found.");

    public static Error VehicleNotFound(Guid vehicleId) =>
        Error.Validation("Pricing.Vehicle.NotFound", $"Vehicle '{vehicleId}' does not exist or does not belong to the partner.");

    public static Error NoTariff(VehicleClass vehicleClass) =>
        Error.Conflict("Pricing.NoTariff", $"The partner has no active tariff for class {vehicleClass}.");

    public static Error DuplicateTariff =>
        Error.Conflict("Pricing.Tariff.Duplicate", "A tariff for this class / vehicle already exists.");

    public static Error DuplicatePromoCode(string code) =>
        Error.Conflict("Pricing.PromoCode.Duplicate", $"Promo code '{code}' already exists.");

    public static Error DuplicateExtra(ExtraType type) =>
        Error.Conflict("Pricing.Extra.Duplicate", $"Extra {type} is already in the catalogue.");

    public static Error ExtraNotAvailable(ExtraType type) =>
        Error.Conflict("Pricing.Extra.NotAvailable", $"Extra {type} is not offered by this partner.");

    public static Error YoungDriverFeeNotConfigured =>
        Error.Conflict(
            "Pricing.YoungDriverFee.NotConfigured",
            "The driver is under the age limit, but the partner has no active YoungDriverFee in its extras catalogue.");

    public static Error PromoNotFound(string code) =>
        Error.Validation("Pricing.Promo.NotFound", $"Promo code '{code}' does not exist.");

    public static Error PromoInactive(string code) =>
        Error.Conflict("Pricing.Promo.Inactive", $"Promo code '{code}' is not active.");

    public static Error PromoNotYetValid(string code, DateOnly from) =>
        Error.Conflict("Pricing.Promo.NotYetValid", $"Promo code '{code}' is valid from {from:yyyy-MM-dd}.");

    public static Error PromoExpired(string code, DateOnly to) =>
        Error.Conflict("Pricing.Promo.Expired", $"Promo code '{code}' expired on {to:yyyy-MM-dd}.");

    public static Error PromoExhausted(string code) =>
        Error.Conflict("Pricing.Promo.Exhausted", $"Promo code '{code}' has reached its maximum number of uses.");

    public static Error Forbidden =>
        Error.Forbidden("Pricing.Forbidden", "You are not allowed to manage pricing of this partner.");
}
