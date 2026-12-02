using RentCar.Shared.Results;

namespace RentCar.Modules.Payments.Domain.Invoicing;

/// <summary>
/// BUILDER pattern (spec §12, #3). An invoice has many optional parts (booking, period, B2B buyer, note,
/// VAT mode); the builder assembles them step by step and computes net / VAT / gross per line, rounded to
/// 2 decimals, so the totals are always the exact sum of the lines.
/// </summary>
public sealed class InvoiceBuilder
{
    private readonly List<(string Description, decimal Quantity, decimal UnitPrice)> _lines = [];
    private Guid _partnerId;
    private string? _number;
    private int _year;
    private int _sequence;
    private InvoiceType _type;
    private DateTime _issuedAt;
    private DateOnly _issueDate;
    private InvoiceParty? _seller;
    private InvoiceParty? _buyer;
    private Guid? _customerId;
    private Guid? _corporateAccountId;
    private Guid? _bookingId;
    private DateOnly? _periodFrom;
    private DateOnly? _periodTo;
    private string _currency = "MDL";
    private decimal _vatRate = 20m;
    private bool _pricesIncludeVat = true;
    private string? _note;
    private string? _sourceReference;

    public InvoiceBuilder ForPartner(Guid partnerId, InvoiceParty seller)
    {
        _partnerId = partnerId;
        _seller = seller;
        return this;
    }

    public InvoiceBuilder WithNumber(string number, int year, int sequence)
    {
        _number = number;
        _year = year;
        _sequence = sequence;
        return this;
    }

    public InvoiceBuilder OfType(InvoiceType type)
    {
        _type = type;
        return this;
    }

    public InvoiceBuilder IssuedAt(DateTime utc, DateOnly localDate)
    {
        _issuedAt = utc;
        _issueDate = localDate;
        return this;
    }

    public InvoiceBuilder BilledTo(InvoiceParty buyer, Guid? customerId = null, Guid? corporateAccountId = null)
    {
        _buyer = buyer;
        _customerId = customerId;
        _corporateAccountId = corporateAccountId;
        return this;
    }

    public InvoiceBuilder ForBooking(Guid bookingId)
    {
        _bookingId = bookingId;
        return this;
    }

    public InvoiceBuilder ForPeriod(DateOnly from, DateOnly to)
    {
        _periodFrom = from;
        _periodTo = to;
        return this;
    }

    public InvoiceBuilder InCurrency(string currency)
    {
        _currency = currency;
        return this;
    }

    /// <param name="ratePercent">e.g. 20 for 20%.</param>
    /// <param name="pricesIncludeVat">Consumer prices are VAT-inclusive: VAT is extracted from them.</param>
    public InvoiceBuilder WithVat(decimal ratePercent, bool pricesIncludeVat)
    {
        _vatRate = ratePercent;
        _pricesIncludeVat = pricesIncludeVat;
        return this;
    }

    public InvoiceBuilder AddLine(string description, decimal quantity, decimal unitPrice)
    {
        _lines.Add((description, quantity, unitPrice));
        return this;
    }

    public InvoiceBuilder WithNote(string note)
    {
        _note = note;
        return this;
    }

    /// <summary>Optional: what the invoice is for, when a booking can have several invoices of the type.</summary>
    public InvoiceBuilder WithSourceReference(string reference)
    {
        _sourceReference = reference;
        return this;
    }

    public Result<Invoice> Build()
    {
        if (_seller is null || _partnerId == Guid.Empty) return Invalid("seller");
        if (_buyer is null) return Invalid("buyer");
        if (string.IsNullOrWhiteSpace(_number)) return Invalid("number");
        if (_lines.Count == 0) return Invalid("at least one line");
        if (_vatRate < 0) return Invalid("a non-negative VAT rate");

        var lines = _lines.Select(l => CalculateLine(l.Description, l.Quantity, l.UnitPrice)).ToList();
        if (lines.Sum(l => l.GrossAmount) < 0) return Invalid("a non-negative total");

        var invoice = new Invoice(_partnerId, _number, _year, _sequence, _type, _issuedAt, _issueDate, _seller, _buyer,
            _customerId, _corporateAccountId, _bookingId, _periodFrom, _periodTo, _currency, _vatRate, _pricesIncludeVat, lines, _note);
        if (_sourceReference is not null) invoice.AttachSource(_sourceReference);
        return invoice;
    }

    private InvoiceLine CalculateLine(string description, decimal quantity, decimal unitPrice)
    {
        var amount = PaymentMoney.Round(quantity * unitPrice);
        var rate = _vatRate / 100m;

        if (_pricesIncludeVat)
        {
            var net = PaymentMoney.Round(amount / (1 + rate));
            return new InvoiceLine(description, quantity, unitPrice, net, amount - net, amount);
        }

        var vat = PaymentMoney.Round(amount * rate);
        return new InvoiceLine(description, quantity, unitPrice, amount, vat, amount + vat);
    }

    private static Error Invalid(string missing) => Error.Validation("Payments.Invoice.Incomplete", $"The invoice needs {missing}.");
}

/// <summary>Common header of every invoice.</summary>
public sealed record InvoiceHeader(
    Guid PartnerId,
    InvoiceParty Seller,
    InvoiceParty Buyer,
    string Number,
    int Year,
    int Sequence,
    DateTime IssuedAtUtc,
    DateOnly IssueDate,
    string Currency,
    decimal VatRate,
    bool PricesIncludeVat,
    Guid? CustomerId = null,
    Guid? CorporateAccountId = null);

public sealed record InvoiceItem(string Description, decimal Amount);

/// <summary>
/// Director of the Builder: knows the recipe of each invoice type (spec §4) — rental, after-return fees,
/// cancellation / no-show penalty, monthly B2B — and drives a fresh <see cref="InvoiceBuilder"/> for each.
/// </summary>
public sealed class InvoiceDirector
{
    public Result<Invoice> BuildRentalInvoice(InvoiceHeader header, Guid bookingId, DateOnly from, DateOnly to, IEnumerable<InvoiceItem> priceLines) =>
        Start(header, InvoiceType.Rental)
            .ForBooking(bookingId)
            .ForPeriod(from, to)
            .AddItems(priceLines)
            .WithNote($"Închiriere auto {from:dd.MM.yyyy} – {to:dd.MM.yyyy}, rezervarea {Short(bookingId)}.")
            .Build();

    public Result<Invoice> BuildReturnFeesInvoice(InvoiceHeader header, Guid bookingId, IEnumerable<InvoiceItem> fees) =>
        Start(header, InvoiceType.ReturnFees)
            .ForBooking(bookingId)
            .AddItems(fees)
            .WithNote($"Taxe după returnarea vehiculului, rezervarea {Short(bookingId)}. Reținute din garanție unde a fost posibil.")
            .Build();

    public Result<Invoice> BuildPenaltyInvoice(InvoiceHeader header, Guid bookingId, string description, decimal amount) =>
        Start(header, InvoiceType.Penalty)
            .ForBooking(bookingId)
            .AddLine($"{description} – rezervarea {Short(bookingId)}", 1, amount)
            .WithNote("Penalizare conform politicii de anulare / neprezentare a companiei.")
            .Build();

    /// <summary>A damage found after the booking was closed (no deposit any more): its own invoice, one per damage case.</summary>
    public Result<Invoice> BuildLateDamageInvoice(InvoiceHeader header, Guid bookingId, Guid damageCaseId, string description, decimal amount) =>
        Start(header, InvoiceType.LateDamage)
            .ForBooking(bookingId)
            .WithSourceReference(LateDamageReference(damageCaseId))
            .AddLine($"Daună constatată după returnare – {description}", 1, amount)
            .WithNote($"Daună constatată după închiderea rezervării {Short(bookingId)}, aprobată de operator (caz {Short(damageCaseId)}). Garanția fusese deja eliberată.")
            .Build();

    public static string LateDamageReference(Guid damageCaseId) => $"damage-case:{damageCaseId:N}";

    public Result<Invoice> BuildMonthlyB2BInvoice(InvoiceHeader header, DateOnly from, DateOnly to, string frameworkContract, IEnumerable<(Guid BookingId, InvoiceItem Item)> items) =>
        Start(header, InvoiceType.MonthlyB2B)
            .ForPeriod(from, to)
            .AddItems(items.Select(i => i.Item with { Description = $"Rez. {Short(i.BookingId)} – {i.Item.Description}" }))
            .WithNote($"Factură lunară {from:MM.yyyy} conform contractului-cadru {frameworkContract}. Plata prin transfer bancar.")
            .Build();

    private static InvoiceBuilder Start(InvoiceHeader h, InvoiceType type) =>
        new InvoiceBuilder()
            .ForPartner(h.PartnerId, h.Seller)
            .WithNumber(h.Number, h.Year, h.Sequence)
            .OfType(type)
            .IssuedAt(h.IssuedAtUtc, h.IssueDate)
            .BilledTo(h.Buyer, h.CustomerId, h.CorporateAccountId)
            .InCurrency(h.Currency)
            .WithVat(h.VatRate, h.PricesIncludeVat);

    private static string Short(Guid id) => id.ToString("N")[..8].ToUpperInvariant();
}

internal static class InvoiceBuilderExtensions
{
    public static InvoiceBuilder AddItems(this InvoiceBuilder builder, IEnumerable<InvoiceItem> items)
    {
        foreach (var item in items)
        {
            builder.AddLine(item.Description, 1, item.Amount);
        }

        return builder;
    }
}
