using System.Text.RegularExpressions;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Domain.Templates;

/// <summary>
/// Terms and conditions of a company (spec §6): text with {{Placeholder}}s filled in when a contract is generated.
/// The filled-in text is copied into the contract, so later template edits never change a signed contract.
/// </summary>
public sealed class ContractTemplate : AggregateRoot
{
    public const string DefaultTitle = "Contract de închiriere auto";

    public const string DefaultBody =
        """
        1. Obiectul contractului. {{CompanyName}} (IDNO {{CompanyIdno}}), în calitate de locator, dă în folosință temporară locatarului {{CustomerName}} vehiculul {{Vehicle}}, nr. de înmatriculare {{RegistrationNumber}}, în perioada {{PickupAt}} – {{ReturnAt}}.
        2. Predarea și returnarea. Vehiculul se predă la {{PickupLocation}} și se returnează la {{ReturnLocation}}, curat și cu același nivel de combustibil. Întârzierea, kilometrii peste limita inclusă, combustibilul lipsă și curățenia se taxează conform politicii locatorului.
        3. Prețul. Prețul închirierii este {{Total}} {{Currency}}, detaliat în prezentul contract. Garanția de {{Deposit}} {{Currency}} se blochează la predare și se eliberează după returnare, minus taxele datorate.
        4. Obligațiile locatarului. Vehiculul este condus doar de locatar (sau de șoferii declarați), nu se subînchiriază și nu se folosește în competiții. Fumatul și transportul animalelor fără cușcă sunt interzise.
        5. Daune și amenzi. Locatarul răspunde pentru daunele produse din vina sa în limita garanției, cu excepția celor acoperite de asigurarea CASCO, și pentru amenzile de circulație din perioada închirierii.
        6. Semnare. Contractul se semnează electronic prin cod de confirmare (OTP) și prin semnătura olografă desenată la predare. Orice modificare (prelungire, schimbarea vehiculului) se face prin act adițional.
        """;

    public const string DefaultCorporateClause =
        """
        7. Client corporativ. Prezentul contract se încheie în baza contractului-cadru nr. {{FrameworkContractNumber}} dintre {{CompanyName}} și {{CorporateName}} (IDNO {{CorporateIdno}}); {{CustomerName}} conduce vehiculul în numele acestuia. Plata se face conform contractului-cadru.
        """;

    private ContractTemplate()
    {
        // EF Core
    }

    private ContractTemplate(Guid partnerId, string title, string body, string corporateClause)
    {
        PartnerId = partnerId;
        Title = title;
        Body = body;
        CorporateClause = corporateClause;
    }

    public Guid PartnerId { get; private set; }

    public string Title { get; private set; } = null!;

    public string Body { get; private set; } = null!;

    /// <summary>Appended for B2B contracts.</summary>
    public string CorporateClause { get; private set; } = null!;

    public Guid? UpdatedBy { get; private set; }

    /// <summary>The platform's default terms, used for a company that has not configured its own.</summary>
    public static ContractTemplate CreateDefault(Guid partnerId) => new(partnerId, DefaultTitle, DefaultBody, DefaultCorporateClause);

    public static Result<ContractTemplate> Create(Guid partnerId, string title, string body, string corporateClause, Guid? updatedBy)
    {
        var template = new ContractTemplate(partnerId, DefaultTitle, DefaultBody, DefaultCorporateClause);
        var updated = template.Update(title, body, corporateClause, updatedBy);
        return updated.IsFailure ? updated.Error : template;
    }

    public Result Update(string title, string body, string corporateClause, Guid? updatedBy)
    {
        var unknown = ContractPlaceholders.FindUnknown(body).Concat(ContractPlaceholders.FindUnknown(corporateClause)).Distinct().ToList();
        if (unknown.Count > 0)
        {
            return ContractErrors.UnknownPlaceholders(unknown);
        }

        Title = title.Trim();
        Body = body.Trim();
        CorporateClause = corporateClause.Trim();
        UpdatedBy = updatedBy;
        return Result.Success();
    }
}

/// <summary>The placeholders a template may use, and the renderer that fills them in.</summary>
public static partial class ContractPlaceholders
{
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["ContractNumber"] = "Numărul contractului (CTR-2026-000001)",
        ["ContractDate"] = "Data generării contractului",
        ["CompanyName"] = "Denumirea firmei de închiriere",
        ["CompanyIdno"] = "IDNO-ul firmei",
        ["CompanyEmail"] = "E-mailul firmei",
        ["CompanyPhone"] = "Telefonul firmei",
        ["CustomerName"] = "Numele clientului",
        ["CustomerEmail"] = "E-mailul clientului",
        ["Vehicle"] = "Marca și modelul",
        ["RegistrationNumber"] = "Numărul de înmatriculare",
        ["VehicleClass"] = "Clasa vehiculului",
        ["PickupAt"] = "Data și ora predării (ora locală)",
        ["ReturnAt"] = "Data și ora returnării (ora locală)",
        ["PickupLocation"] = "Locația de predare",
        ["ReturnLocation"] = "Locația de returnare",
        ["Total"] = "Prețul închirierii",
        ["Deposit"] = "Garanția",
        ["Currency"] = "Moneda",
        ["Extras"] = "Extra-urile alese",
        ["CorporateName"] = "B2B: denumirea clientului corporativ",
        ["CorporateIdno"] = "B2B: IDNO-ul clientului corporativ",
        ["FrameworkContractNumber"] = "B2B: numărul contractului-cadru"
    };

    public static IReadOnlyList<string> FindUnknown(string text) =>
        Pattern().Matches(text).Select(m => m.Groups[1].Value).Where(name => !All.ContainsKey(name)).Distinct().ToList();

    /// <summary>Replaces every known placeholder; a value that is not available becomes an empty string.</summary>
    public static string Render(string text, IReadOnlyDictionary<string, string> values) =>
        Pattern().Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var value) ? value : All.ContainsKey(m.Groups[1].Value) ? string.Empty : m.Value);

    [GeneratedRegex(@"\{\{\s*([A-Za-z]+)\s*\}\}")]
    private static partial Regex Pattern();
}
