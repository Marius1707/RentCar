using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Domain.Building;

/// <summary>Everything a contract is built from (gathered from Booking's event and the other modules' directories).</summary>
public sealed record ContractSource(
    Guid BookingId,
    DateTime ConfirmedAt,
    string Number,
    int Year,
    int Sequence,
    ContractCompany Company,
    ContractCustomer Customer,
    ContractVehicle Vehicle,
    ContractPeriod Period,
    string Currency,
    IReadOnlyList<ContractPriceLine> PriceLines,
    decimal Total,
    IReadOnlyList<ContractExtra> Extras,
    decimal Deposit,
    string ConditionsTemplate,
    string CorporateClauseTemplate,
    TimeZoneInfo TimeZone);

/// <summary>
/// DIRECTOR of the Builder pattern: the recipes. Which steps, in which order, with which options —
/// a standard contract, a B2B contract (framework contract clause) and the two kinds of addendum.
/// </summary>
public sealed class ContractDirector
{
    /// <summary>Client signs with an OTP code and with the drawn signature at handover.</summary>
    public const SignatureRequirement ContractSignatures = SignatureRequirement.ClientOtp | SignatureRequirement.ClientHandwritten;

    /// <summary>An addendum is usually signed remotely (the car is with the client): OTP only.</summary>
    public const SignatureRequirement AddendumSignatures = SignatureRequirement.ClientOtp;

    public Result<RentalContract> BuildStandard(RentalContractBuilder builder, ContractSource source, DateTime utcNow) =>
        Common(builder, source)
            .WithConditions(source.ConditionsTemplate)
            .RequireSignatures(ContractSignatures)
            .Build(utcNow);

    /// <summary>B2B: the corporate client is a party and the framework-contract clause is added to the conditions.</summary>
    public Result<RentalContract> BuildCorporate(RentalContractBuilder builder, ContractSource source, ContractCorporateClient corporate, DateTime utcNow) =>
        Common(builder, source)
            .ForCorporateClient(corporate)
            .WithConditions($"{source.ConditionsTemplate.TrimEnd()}\n{source.CorporateClauseTemplate.Trim()}")
            .RequireSignatures(ContractSignatures)
            .Build(utcNow);

    public Result<PreparedAddendum> BuildReturnChangeAddendum(
        AddendumBuilder builder, RentalContract contract, DateTime newReturnAt, decimal priceChange, IEnumerable<ContractPriceLine> lines, decimal newTotal,
        string sourceKey, TimeZoneInfo timeZone, DateTime utcNow) =>
        builder.Reset()
            .For(contract)
            .InTimeZone(timeZone)
            .ChangeReturn(newReturnAt, priceChange, lines, newTotal)
            .FromSource(sourceKey)
            .RequireSignatures(AddendumSignatures)
            .Build(utcNow);

    public Result<PreparedAddendum> BuildVehicleChangeAddendum(
        AddendumBuilder builder, RentalContract contract, ContractVehicle vehicle, string sourceKey, TimeZoneInfo timeZone, DateTime utcNow) =>
        builder.Reset()
            .For(contract)
            .InTimeZone(timeZone)
            .ChangeVehicle(vehicle)
            .FromSource(sourceKey)
            .RequireSignatures(AddendumSignatures)
            .Build(utcNow);

    private static RentalContractBuilder Common(RentalContractBuilder builder, ContractSource source) =>
        builder.Reset()
            .ForBooking(source.BookingId, source.ConfirmedAt)
            .WithNumber(source.Number, source.Year, source.Sequence)
            .InTimeZone(source.TimeZone)
            .WithParties(source.Company, source.Customer)
            .WithVehicle(source.Vehicle)
            .WithPeriod(source.Period)
            .WithPrice(source.Currency, source.PriceLines, source.Total)
            .WithExtras(source.Extras)
            .WithDeposit(source.Deposit);
}
