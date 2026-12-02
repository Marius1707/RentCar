using System.Globalization;
using System.Text;
using RentCar.Shared.Domain;

namespace RentCar.Modules.Payments.Domain.Invoicing;

public enum InvoiceType
{
    /// <summary>Rental price (spec §4), issued when the rental is completed.</summary>
    Rental,

    /// <summary>Fuel, extra km, late return, cleaning, damage, fines.</summary>
    ReturnFees,

    /// <summary>Cancellation or no-show penalty.</summary>
    Penalty,

    /// <summary>Monthly invoice of a corporate (B2B) client.</summary>
    MonthlyB2B,

    /// <summary>A damage found after the booking was closed, approved by an operator (one invoice per damage case).</summary>
    LateDamage
}

public sealed record InvoiceParty(string Name, string? FiscalCode, string? Address, string? Email);

public sealed class InvoiceLine
{
    private InvoiceLine()
    {
        // EF Core
    }

    public InvoiceLine(string description, decimal quantity, decimal unitPrice, decimal netAmount, decimal vatAmount, decimal grossAmount)
    {
        Description = description;
        Quantity = quantity;
        UnitPrice = unitPrice;
        NetAmount = netAmount;
        VatAmount = vatAmount;
        GrossAmount = grossAmount;
    }

    public string Description { get; private set; } = null!;

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal NetAmount { get; private set; }

    public decimal VatAmount { get; private set; }

    public decimal GrossAmount { get; private set; }
}

/// <summary>Invoice of a company, numbered per company and year (e.g. AUTORENT-2026-000123). Built by <see cref="InvoiceBuilder"/>.</summary>
public sealed class Invoice : AggregateRoot
{
    private List<InvoiceLine> _lines = [];

    private Invoice()
    {
        // EF Core
    }

    internal Invoice(
        Guid partnerId,
        string number,
        int year,
        int sequence,
        InvoiceType type,
        DateTime issuedAt,
        DateOnly issueDate,
        InvoiceParty seller,
        InvoiceParty buyer,
        Guid? customerId,
        Guid? corporateAccountId,
        Guid? bookingId,
        DateOnly? periodFrom,
        DateOnly? periodTo,
        string currency,
        decimal vatRate,
        bool pricesIncludeVat,
        IEnumerable<InvoiceLine> lines,
        string? note)
    {
        PartnerId = partnerId;
        Number = number;
        Year = year;
        Sequence = sequence;
        Type = type;
        IssuedAt = issuedAt;
        IssueDate = issueDate;
        SellerName = seller.Name;
        SellerFiscalCode = seller.FiscalCode;
        SellerAddress = seller.Address;
        BuyerName = buyer.Name;
        BuyerFiscalCode = buyer.FiscalCode;
        BuyerAddress = buyer.Address;
        BuyerEmail = buyer.Email;
        CustomerId = customerId;
        CorporateAccountId = corporateAccountId;
        BookingId = bookingId;
        PeriodFrom = periodFrom;
        PeriodTo = periodTo;
        Currency = currency;
        VatRate = vatRate;
        PricesIncludeVat = pricesIncludeVat;
        _lines = lines.ToList();
        Note = note;
        TotalNet = _lines.Sum(l => l.NetAmount);
        TotalVat = _lines.Sum(l => l.VatAmount);
        TotalGross = _lines.Sum(l => l.GrossAmount);
        Raise(new InvoiceIssuedIntegrationEvent(Id, partnerId, customerId, corporateAccountId, bookingId, number, type.ToString(), TotalGross, currency, buyer.Email, issuedAt));
    }

    public Guid PartnerId { get; private set; }

    public string Number { get; private set; } = null!;

    public int Year { get; private set; }

    public int Sequence { get; private set; }

    public InvoiceType Type { get; private set; }

    public DateTime IssuedAt { get; private set; }

    /// <summary>Local (Chisinau) date printed on the invoice.</summary>
    public DateOnly IssueDate { get; private set; }

    public string SellerName { get; private set; } = null!;

    public string? SellerFiscalCode { get; private set; }

    public string? SellerAddress { get; private set; }

    public string BuyerName { get; private set; } = null!;

    public string? BuyerFiscalCode { get; private set; }

    public string? BuyerAddress { get; private set; }

    public string? BuyerEmail { get; private set; }

    public Guid? CustomerId { get; private set; }

    public Guid? CorporateAccountId { get; private set; }

    public Guid? BookingId { get; private set; }

    public DateOnly? PeriodFrom { get; private set; }

    public DateOnly? PeriodTo { get; private set; }

    public string Currency { get; private set; } = "MDL";

    /// <summary>Percent, e.g. 20.</summary>
    public decimal VatRate { get; private set; }

    public bool PricesIncludeVat { get; private set; }

    public IReadOnlyList<InvoiceLine> Lines => _lines;

    public decimal TotalNet { get; private set; }

    public decimal TotalVat { get; private set; }

    public decimal TotalGross { get; private set; }

    public string? Note { get; private set; }

    /// <summary>What the invoice was issued for when a booking can have several of its type (e.g. the damage case).</summary>
    public string? SourceReference { get; private set; }

    internal void AttachSource(string reference) => SourceReference = reference;
}

/// <summary>Per company and year counter for invoice numbers. Optimistic concurrency guards concurrent issuing.</summary>
public sealed class InvoiceSequence : AggregateRoot
{
    private InvoiceSequence()
    {
        // EF Core
    }

    public InvoiceSequence(Guid partnerId, int year, string prefix)
    {
        PartnerId = partnerId;
        Year = year;
        Prefix = prefix;
    }

    public Guid PartnerId { get; private set; }

    public int Year { get; private set; }

    public string Prefix { get; private set; } = null!;

    public int LastNumber { get; private set; }

    /// <summary>Next number, e.g. AUTORENT-2026-000123.</summary>
    public (string Number, int Sequence) Next()
    {
        LastNumber++;
        return ($"{Prefix}-{Year}-{LastNumber:000000}", LastNumber);
    }

    /// <summary>Company name → invoice prefix: first word, letters and digits only, no diacritics, upper-case.</summary>
    public static string PrefixFrom(string companyName)
    {
        var normalized = companyName.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) builder.Append(char.ToUpperInvariant(c));
            else if (builder.Length > 0) break;
            if (builder.Length == 10) break;
        }

        return builder.Length > 0 ? builder.ToString() : "INV";
    }
}

/// <summary>A B2B amount waiting for the monthly invoice of its corporate client.</summary>
public sealed class BillableItem : BaseEntity
{
    private BillableItem()
    {
        // EF Core
    }

    public BillableItem(Guid partnerId, Guid corporateAccountId, Guid customerId, Guid bookingId, string source, int lineNo,
        string description, decimal amount, string currency, DateTime occurredAt)
    {
        PartnerId = partnerId;
        CorporateAccountId = corporateAccountId;
        CustomerId = customerId;
        BookingId = bookingId;
        Source = source;
        LineNo = lineNo;
        Description = description;
        Amount = amount;
        Currency = currency;
        OccurredAt = occurredAt;
    }

    public Guid PartnerId { get; private set; }

    public Guid CorporateAccountId { get; private set; }

    public Guid CustomerId { get; private set; }

    public Guid BookingId { get; private set; }

    /// <summary>"Rental", "ReturnFees", "Penalty".</summary>
    public string Source { get; private set; } = null!;

    public int LineNo { get; private set; }

    public string Description { get; private set; } = null!;

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = "MDL";

    public DateTime OccurredAt { get; private set; }

    public Guid? InvoiceId { get; private set; }

    public void MarkBilled(Guid invoiceId) => InvoiceId = invoiceId;
}
