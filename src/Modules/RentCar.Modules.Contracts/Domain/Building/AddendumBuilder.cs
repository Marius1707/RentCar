using System.Globalization;
using RentCar.Modules.Contracts.Domain.Versioning;
using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Domain.Building;

/// <summary>
/// BUILDER (spec §12, #3) — the addendum (act adițional) of a contract: start from the contract's current terms,
/// apply the changes step by step (new return time and its price, another vehicle), then <see cref="Build"/>
/// computes the differences, the number (CTR-…-A01), the content hash and the contract's terms after the change.
/// </summary>
public sealed class AddendumBuilder
{
    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-MD");

    private RentalContract? _contract;
    private ContractTerms? _terms;
    private AddendumKind? _kind;
    private decimal _priceChange;
    private string? _reason;
    private string? _sourceKey;
    private SignatureRequirement _signatures = SignatureRequirement.ClientOtp;
    private TimeZoneInfo _timeZone = TimeZoneInfo.Utc;

    public AddendumBuilder Reset()
    {
        _contract = null;
        _terms = null;
        _kind = null;
        _priceChange = 0m;
        _reason = null;
        _sourceKey = null;
        _signatures = SignatureRequirement.ClientOtp;
        _timeZone = TimeZoneInfo.Utc;
        return this;
    }

    /// <summary>First step: the contract to change (its current version is the starting point).</summary>
    public AddendumBuilder For(RentalContract contract)
    {
        _contract = contract;
        _terms = contract.Terms;
        return this;
    }

    public AddendumBuilder InTimeZone(TimeZoneInfo timeZone)
    {
        _timeZone = timeZone;
        return this;
    }

    /// <summary>New return time; later = extension, earlier = extension undone. The price lines are appended.</summary>
    public AddendumBuilder ChangeReturn(DateTime newReturnAt, decimal priceChange, IEnumerable<ContractPriceLine> lines, decimal newTotal)
    {
        var terms = RequireContract();
        _kind = newReturnAt >= terms.Period.ReturnAt ? AddendumKind.Extension : AddendumKind.ExtensionCancelled;
        _priceChange += Math.Round(priceChange, 2, MidpointRounding.AwayFromZero);
        _terms = terms with
        {
            Period = terms.Period with { ReturnAt = newReturnAt },
            PriceLines = [.. terms.PriceLines, .. lines],
            Total = Math.Round(newTotal, 2, MidpointRounding.AwayFromZero)
        };
        return this;
    }

    public AddendumBuilder ChangeVehicle(ContractVehicle vehicle)
    {
        var terms = RequireContract();
        _kind ??= AddendumKind.VehicleChange;
        _terms = terms with { Vehicle = vehicle };
        return this;
    }

    public AddendumBuilder WithReason(string reason)
    {
        _reason = reason;
        return this;
    }

    /// <summary>The event that caused the change (one addendum per event, even if it is delivered twice).</summary>
    public AddendumBuilder FromSource(string sourceKey)
    {
        _sourceKey = sourceKey;
        return this;
    }

    public AddendumBuilder RequireSignatures(SignatureRequirement signatures)
    {
        _signatures = signatures;
        return this;
    }

    public Result<PreparedAddendum> Build(DateTime utcNow)
    {
        var missing = new List<string>();
        if (_contract is null) missing.Add("contract");
        if (_kind is null) missing.Add("change");
        if (string.IsNullOrWhiteSpace(_sourceKey)) missing.Add("source");
        if (missing.Count > 0) return ContractErrors.Incomplete(missing);

        var contract = _contract!;
        var changes = ContractComparer.Compare(contract.Terms, _terms!);
        if (changes.Count == 0) return ContractErrors.NothingChanged;

        var sequence = contract.NextAddendumSequence;
        var number = $"{contract.Number}-A{sequence:00}";
        var fromVersion = contract.CurrentVersion;
        var toVersion = fromVersion + 1;
        var kind = _kind!.Value;

        var addendum = new ContractAddendum(
            contract.Id, number, sequence, kind, Title(kind, number), _reason ?? DefaultDescription(kind, _terms!),
            fromVersion, toVersion, changes, _priceChange, _terms!.Currency, _signatures, _sourceKey!,
            ContractContentHasher.HashAddendum(number, kind, fromVersion, toVersion, changes, _terms!), utcNow);

        return new PreparedAddendum(addendum, _terms!);
    }

    private ContractTerms RequireContract() =>
        _terms ?? throw new InvalidOperationException($"Call {nameof(For)}(contract) before describing the changes.");

    private static string Title(AddendumKind kind, string number) => kind switch
    {
        AddendumKind.Extension => $"Act adițional nr. {number} – prelungirea închirierii",
        AddendumKind.ExtensionCancelled => $"Act adițional nr. {number} – anularea prelungirii",
        AddendumKind.VehicleChange => $"Act adițional nr. {number} – schimbarea vehiculului",
        _ => $"Act adițional nr. {number}"
    };

    private string DefaultDescription(AddendumKind kind, ContractTerms terms) => kind switch
    {
        AddendumKind.Extension or AddendumKind.ExtensionCancelled =>
            $"Data returnării devine {Local(terms.Period.ReturnAt):dd.MM.yyyy HH:mm}; prețul total devine {terms.Total.ToString("N2", Ro)} {terms.Currency}.",
        AddendumKind.VehicleChange => $"Vehiculul închiriat devine {terms.Vehicle.Describe()}.",
        _ => string.Empty
    };

    private DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _timeZone);
}
