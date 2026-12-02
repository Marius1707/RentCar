namespace RentCar.Modules.Contracts.Domain;

// The content of one version of a rental contract. Immutable: a change (addendum) produces a new ContractTerms,
// and the previous one is kept in a ContractMemento. Stored as jsonb; also the input of the content hash.

/// <summary>The rental company (lessor).</summary>
public sealed record ContractCompany(Guid PartnerId, string Name, string Idno, string Email, string Phone);

/// <summary>The client (lessee / driver), as verified in Identity at generation time.</summary>
public sealed record ContractCustomer(
    Guid UserId,
    string FullName,
    string Email,
    string? Phone,
    DateOnly? DateOfBirth,
    string? LicenseCategory,
    DateOnly? LicenseIssuedOn);

/// <summary>B2B: the company that rents through its framework contract; the customer is its driver.</summary>
public sealed record ContractCorporateClient(
    Guid AccountId,
    string CompanyName,
    string Idno,
    string BillingEmail,
    string? BillingAddress,
    string FrameworkContractNumber,
    bool MonthlyBilling);

public sealed record ContractVehicle(
    Guid VehicleId,
    string Make,
    string Model,
    string RegistrationNumber,
    VehicleClass Class,
    FuelType FuelType,
    Transmission Transmission,
    int Seats)
{
    public string Describe() => $"{Make} {Model} ({RegistrationNumber})";
}

public sealed record ContractLocation(Guid LocationId, string Name, string Address);

/// <summary>UTC interval and the two locations (one-way when they differ).</summary>
public sealed record ContractPeriod(DateTime PickupAt, DateTime ReturnAt, ContractLocation PickupLocation, ContractLocation ReturnLocation);

/// <summary>A line of the detailed price (from the Pricing quote accepted at booking time).</summary>
public sealed record ContractPriceLine(string Kind, string Description, decimal Amount);

public sealed record ContractExtra(ExtraType Type, int Quantity);

/// <param name="Total">Rental price (extras included, deposit excluded).</param>
/// <param name="Conditions">Terms and conditions: the company's template with the placeholders already filled in.</param>
public sealed record ContractTerms(
    ContractCompany Company,
    ContractCustomer Customer,
    ContractCorporateClient? Corporate,
    ContractVehicle Vehicle,
    ContractPeriod Period,
    string Currency,
    IReadOnlyList<ContractPriceLine> PriceLines,
    decimal Total,
    IReadOnlyList<ContractExtra> Extras,
    decimal Deposit,
    string Conditions);

/// <summary>One field that differs between two versions.</summary>
public sealed record ContractDifference(string Field, string? Before, string? After);
