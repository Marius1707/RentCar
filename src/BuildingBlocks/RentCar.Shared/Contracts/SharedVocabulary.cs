namespace RentCar.Shared.Contracts;

// Terms used by several modules. Owned by no module, so none has to reference another.

/// <summary>
/// Vehicle class (spec §2). Fleet assigns it, Pricing prices by it, Booking reserves by it ("or similar").
/// </summary>
public enum VehicleClass
{
    Economy,
    Compact,
    Suv,
    Premium,
    Van
}

public enum FuelType
{
    Petrol,
    Diesel,
    Hybrid,
    PlugInHybrid,
    Electric,
    Lpg
}

public enum Transmission
{
    Manual,
    Automatic
}

/// <summary>Extras offered on the platform (spec §4). Pricing has one decorator class per extra.</summary>
public enum ExtraType
{
    ChildSeat,
    Gps,
    AdditionalDriver,
    FullInsurance,
    UnlimitedKm,
    OneWayDropOff,
    AddressDelivery,
    WinterEquipment,
    RoofRack,
    WifiHotspot,
    CrossBorderPermit,

    /// <summary>Mandatory and automatic for drivers under the company's age limit; cannot be requested.</summary>
    YoungDriverFee
}

/// <summary>Loyalty programme level (spec §5). Used by Pricing for loyalty discounts.</summary>
public enum LoyaltyTier
{
    None,
    Bronze,
    Silver,
    Gold
}

/// <summary>Result of the operator's review of a client's identity and licence documents (spec §5).</summary>
public enum CustomerVerificationStatus
{
    Pending,
    Approved,
    Rejected
}
