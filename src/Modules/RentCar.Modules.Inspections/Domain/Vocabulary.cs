namespace RentCar.Modules.Inspections.Domain;

public enum InspectionStatus
{
    Draft,
    Completed,
    ConfirmedByClient
}

/// <summary>The zones of the vehicle sketch (spec §7).</summary>
public enum VehicleZone
{
    Front,
    Rear,
    Left,
    Right,
    Roof,
    Interior
}

public enum VehicleComponent
{
    // Front / rear
    FrontBumper,
    RearBumper,
    Hood,
    Trunk,
    Windshield,
    RearWindow,
    Headlight,
    Taillight,
    Grille,
    LicensePlate,

    // Sides
    FrontDoor,
    RearDoor,
    Mirror,
    FrontFender,
    RearFender,
    Window,
    Sill,
    FrontRim,
    RearRim,
    FrontTyre,
    RearTyre,

    // Roof
    RoofPanel,
    Sunroof,
    RoofRails,
    Antenna,

    // Interior
    DriverSeat,
    PassengerSeat,
    RearSeats,
    Dashboard,
    SteeringWheel,
    Carpet,
    Headliner,
    CargoArea
}

public enum DamageType
{
    Scratch,
    Dent,
    Crack,

    /// <summary>A part or accessory is missing.</summary>
    Missing
}

public enum EnergySource
{
    Fuel,
    Battery
}

public enum ChecklistCategory
{
    Equipment,
    Documents,
    Condition,
    Return,
    Technical
}

public enum ChecklistResult
{
    NotChecked,
    Ok,
    NotOk,
    NotApplicable
}

public enum DamageCaseStatus
{
    /// <summary>Opened automatically for a new damage found at return.</summary>
    Open,

    /// <summary>The mechanic estimated the repair cost.</summary>
    Estimated,

    /// <summary>The operator approved the amount to charge.</summary>
    Approved,

    /// <summary>Charged to the client (taken from the deposit or invoiced) when the booking was closed.</summary>
    Charged,

    /// <summary>Not charged (operator decision, or covered by the full insurance).</summary>
    Waived
}

/// <summary>Which components belong to which zone — the skeleton of the vehicle sketch.</summary>
public static class VehicleLayout
{
    public static readonly IReadOnlyDictionary<VehicleZone, IReadOnlyList<VehicleComponent>> Components = new Dictionary<VehicleZone, IReadOnlyList<VehicleComponent>>
    {
        [VehicleZone.Front] = [VehicleComponent.FrontBumper, VehicleComponent.Hood, VehicleComponent.Windshield, VehicleComponent.Headlight, VehicleComponent.Grille, VehicleComponent.LicensePlate],
        [VehicleZone.Rear] = [VehicleComponent.RearBumper, VehicleComponent.Trunk, VehicleComponent.RearWindow, VehicleComponent.Taillight, VehicleComponent.LicensePlate],
        [VehicleZone.Left] = Side,
        [VehicleZone.Right] = Side,
        [VehicleZone.Roof] = [VehicleComponent.RoofPanel, VehicleComponent.Sunroof, VehicleComponent.RoofRails, VehicleComponent.Antenna],
        [VehicleZone.Interior] = [VehicleComponent.DriverSeat, VehicleComponent.PassengerSeat, VehicleComponent.RearSeats, VehicleComponent.Dashboard,
            VehicleComponent.SteeringWheel, VehicleComponent.Carpet, VehicleComponent.Headliner, VehicleComponent.CargoArea]
    };

    private static IReadOnlyList<VehicleComponent> Side =>
    [
        VehicleComponent.FrontDoor, VehicleComponent.RearDoor, VehicleComponent.Mirror, VehicleComponent.FrontFender, VehicleComponent.RearFender,
        VehicleComponent.Window, VehicleComponent.Sill, VehicleComponent.FrontRim, VehicleComponent.RearRim, VehicleComponent.FrontTyre, VehicleComponent.RearTyre
    ];

    public static bool Contains(VehicleZone zone, VehicleComponent component) =>
        Components.TryGetValue(zone, out var components) && components.Contains(component);
}
