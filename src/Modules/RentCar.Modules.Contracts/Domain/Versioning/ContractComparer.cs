using System.Globalization;

namespace RentCar.Modules.Contracts.Domain.Versioning;

/// <summary>Field-by-field differences between two versions of the contract terms.</summary>
public static class ContractComparer
{
    public static IReadOnlyList<ContractDifference> Compare(ContractTerms before, ContractTerms after)
    {
        var differences = new List<ContractDifference>();

        void Add(string field, string? a, string? b)
        {
            if (!string.Equals(a, b, StringComparison.Ordinal))
            {
                differences.Add(new ContractDifference(field, a, b));
            }
        }

        Add("Company", Party(before.Company), Party(after.Company));
        Add("Customer", Customer(before.Customer), Customer(after.Customer));
        Add("Corporate", Corporate(before.Corporate), Corporate(after.Corporate));
        Add("Vehicle", before.Vehicle.Describe(), after.Vehicle.Describe());
        Add("Vehicle.Class", before.Vehicle.Class.ToString(), after.Vehicle.Class.ToString());
        Add("Period.PickupAt", Time(before.Period.PickupAt), Time(after.Period.PickupAt));
        Add("Period.ReturnAt", Time(before.Period.ReturnAt), Time(after.Period.ReturnAt));
        Add("Period.PickupLocation", Location(before.Period.PickupLocation), Location(after.Period.PickupLocation));
        Add("Period.ReturnLocation", Location(before.Period.ReturnLocation), Location(after.Period.ReturnLocation));
        Add("Currency", before.Currency, after.Currency);
        Add("Total", Money(before.Total), Money(after.Total));
        Add("Deposit", Money(before.Deposit), Money(after.Deposit));
        Add("Extras", Extras(before.Extras), Extras(after.Extras));

        // Price lines as multisets: report what was removed and what was added.
        var removed = Lines(before.PriceLines);
        var added = new List<string>();
        foreach (var line in Lines(after.PriceLines))
        {
            if (!removed.Remove(line))
            {
                added.Add(line);
            }
        }

        differences.AddRange(removed.Select(l => new ContractDifference("PriceLines", l, null)));
        differences.AddRange(added.Select(l => new ContractDifference("PriceLines", null, l)));

        Add("Conditions", before.Conditions, after.Conditions);
        return differences;
    }

    private static string Party(ContractCompany c) => $"{c.Name} (IDNO {c.Idno})";

    private static string Customer(ContractCustomer c) => $"{c.FullName} <{c.Email}>";

    private static string? Corporate(ContractCorporateClient? c) => c is null ? null : $"{c.CompanyName} (IDNO {c.Idno}), contract-cadru {c.FrameworkContractNumber}";

    private static string Location(ContractLocation l) => $"{l.Name}, {l.Address}";

    private static string Time(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Extras(IReadOnlyList<ContractExtra> extras) =>
        extras.Count == 0 ? "—" : string.Join(", ", extras.OrderBy(e => e.Type).Select(e => $"{e.Type} × {e.Quantity}"));

    private static List<string> Lines(IReadOnlyList<ContractPriceLine> lines) =>
        lines.Select(l => $"{l.Description}: {Money(l.Amount)}").ToList();
}
