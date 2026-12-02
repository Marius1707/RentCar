using System.Globalization;
using RentCar.Modules.Contracts.Domain.Templates;
using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Domain.Building;

/// <summary>
/// BUILDER (spec §12, #3) — the rental contract, step by step: parties → vehicle → interval → price → extras →
/// deposit → conditions → signatures. Each step is a separate call; <see cref="Build"/> checks that the mandatory
/// steps were done and fills the placeholders of the conditions with the collected data. The recipes (standard,
/// B2B) live in <see cref="ContractDirector"/>.
/// </summary>
public sealed class RentalContractBuilder
{
    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-MD");

    private Guid? _bookingId;
    private DateTime _confirmedAt;
    private (string Number, int Year, int Sequence)? _number;
    private ContractCompany? _company;
    private ContractCustomer? _customer;
    private ContractCorporateClient? _corporate;
    private ContractVehicle? _vehicle;
    private ContractPeriod? _period;
    private string? _currency;
    private List<ContractPriceLine>? _lines;
    private decimal? _total;
    private List<ContractExtra> _extras = [];
    private decimal? _deposit;
    private string? _conditionsTemplate;
    private SignatureRequirement _signatures = SignatureRequirement.None;
    private TimeZoneInfo _timeZone = TimeZoneInfo.Utc;

    public RentalContractBuilder Reset()
    {
        _bookingId = null;
        _confirmedAt = default;
        _number = null;
        _company = null;
        _customer = null;
        _corporate = null;
        _vehicle = null;
        _period = null;
        _currency = null;
        _lines = null;
        _total = null;
        _extras = [];
        _deposit = null;
        _conditionsTemplate = null;
        _signatures = SignatureRequirement.None;
        _timeZone = TimeZoneInfo.Utc;
        return this;
    }

    /// <param name="confirmedAt">When the booking was confirmed (idempotency key of the generation).</param>
    public RentalContractBuilder ForBooking(Guid bookingId, DateTime confirmedAt)
    {
        _bookingId = bookingId;
        _confirmedAt = confirmedAt;
        return this;
    }

    public RentalContractBuilder WithNumber(string number, int year, int sequence)
    {
        _number = (number, year, sequence);
        return this;
    }

    /// <summary>Time zone for the dates written into the conditions (the database keeps UTC).</summary>
    public RentalContractBuilder InTimeZone(TimeZoneInfo timeZone)
    {
        _timeZone = timeZone;
        return this;
    }

    public RentalContractBuilder WithParties(ContractCompany company, ContractCustomer customer)
    {
        _company = company;
        _customer = customer;
        return this;
    }

    /// <summary>Optional: B2B — the customer drives for a corporate client with a framework contract.</summary>
    public RentalContractBuilder ForCorporateClient(ContractCorporateClient corporate)
    {
        _corporate = corporate;
        return this;
    }

    public RentalContractBuilder WithVehicle(ContractVehicle vehicle)
    {
        _vehicle = vehicle;
        return this;
    }

    public RentalContractBuilder WithPeriod(ContractPeriod period)
    {
        _period = period;
        return this;
    }

    /// <summary>The detailed price accepted at booking time (Pricing quote lines, deposit excluded).</summary>
    public RentalContractBuilder WithPrice(string currency, IEnumerable<ContractPriceLine> lines, decimal total)
    {
        _currency = currency;
        _lines = lines.ToList();
        _total = total;
        return this;
    }

    public RentalContractBuilder WithExtras(IEnumerable<ContractExtra> extras)
    {
        _extras = extras.ToList();
        return this;
    }

    public RentalContractBuilder WithDeposit(decimal amount)
    {
        _deposit = amount;
        return this;
    }

    /// <summary>Terms and conditions with {{placeholders}}; rendered at <see cref="Build"/>.</summary>
    public RentalContractBuilder WithConditions(string template)
    {
        _conditionsTemplate = template;
        return this;
    }

    public RentalContractBuilder RequireSignatures(SignatureRequirement signatures)
    {
        _signatures = signatures;
        return this;
    }

    public Result<RentalContract> Build(DateTime utcNow)
    {
        var missing = new List<string>();
        if (_bookingId is null) missing.Add("booking");
        if (_number is null) missing.Add("number");
        if (_company is null || _customer is null) missing.Add("parties");
        if (_vehicle is null) missing.Add("vehicle");
        if (_period is null) missing.Add("period");
        else if (_period.ReturnAt <= _period.PickupAt) missing.Add("period (return after pickup)");
        if (_currency is null || _lines is null || _total is null) missing.Add("price");
        else if (_total < 0) missing.Add("price (not negative)");
        if (_deposit is null) missing.Add("deposit");
        else if (_deposit < 0) missing.Add("deposit (not negative)");
        if (string.IsNullOrWhiteSpace(_conditionsTemplate)) missing.Add("conditions");
        if (_signatures == SignatureRequirement.None) missing.Add("signatures");

        if (missing.Count > 0)
        {
            return ContractErrors.Incomplete(missing);
        }

        var (number, year, sequence) = _number!.Value;
        var terms = new ContractTerms(
            _company!, _customer!, _corporate, _vehicle!, _period!, _currency!, _lines!, Money(_total!.Value), _extras, Money(_deposit!.Value),
            Conditions: string.Empty);
        terms = terms with { Conditions = ContractPlaceholders.Render(_conditionsTemplate!, Values(terms, number, utcNow)).Trim() };

        return new RentalContract(
            _bookingId!.Value, _company!.PartnerId, _customer!.UserId, number, year, sequence,
            _corporate is null ? ContractKind.Standard : ContractKind.Corporate,
            terms, _signatures, _confirmedAt, utcNow);
    }

    private Dictionary<string, string> Values(ContractTerms terms, string number, DateTime utcNow) => new()
    {
        ["ContractNumber"] = number,
        ["ContractDate"] = Local(utcNow).ToString("dd.MM.yyyy", Ro),
        ["CompanyName"] = terms.Company.Name,
        ["CompanyIdno"] = terms.Company.Idno,
        ["CompanyEmail"] = terms.Company.Email,
        ["CompanyPhone"] = terms.Company.Phone,
        ["CustomerName"] = terms.Customer.FullName,
        ["CustomerEmail"] = terms.Customer.Email,
        ["Vehicle"] = $"{terms.Vehicle.Make} {terms.Vehicle.Model}",
        ["RegistrationNumber"] = terms.Vehicle.RegistrationNumber,
        ["VehicleClass"] = terms.Vehicle.Class.ToString(),
        ["PickupAt"] = Local(terms.Period.PickupAt).ToString("dd.MM.yyyy HH:mm", Ro),
        ["ReturnAt"] = Local(terms.Period.ReturnAt).ToString("dd.MM.yyyy HH:mm", Ro),
        ["PickupLocation"] = $"{terms.Period.PickupLocation.Name} ({terms.Period.PickupLocation.Address})",
        ["ReturnLocation"] = $"{terms.Period.ReturnLocation.Name} ({terms.Period.ReturnLocation.Address})",
        ["Total"] = terms.Total.ToString("N2", Ro),
        ["Deposit"] = terms.Deposit.ToString("N2", Ro),
        ["Currency"] = terms.Currency,
        ["Extras"] = terms.Extras.Count == 0 ? "—" : string.Join(", ", terms.Extras.Select(e => $"{e.Type} × {e.Quantity}")),
        ["CorporateName"] = terms.Corporate?.CompanyName ?? string.Empty,
        ["CorporateIdno"] = terms.Corporate?.Idno ?? string.Empty,
        ["FrameworkContractNumber"] = terms.Corporate?.FrameworkContractNumber ?? string.Empty
    };

    private DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _timeZone);

    private static decimal Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
