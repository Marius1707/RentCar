using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RentCar.Modules.Payments.Application.Invoicing;
using RentCar.Modules.Payments.Domain.Invoicing;

namespace RentCar.Modules.Payments.Infrastructure;

/// <summary>Invoice → PDF with QuestPDF (Community licence).</summary>
internal sealed class QuestPdfInvoiceRenderer : IInvoicePdfRenderer
{
    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-MD");

    public byte[] Render(Invoice invoice) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(10));

            page.Header().Row(row =>
            {
                row.RelativeItem().Column(col =>
                {
                    col.Item().Text(invoice.SellerName).Bold().FontSize(14);
                    if (invoice.SellerFiscalCode is { } idno) col.Item().Text($"IDNO: {idno}");
                    if (invoice.SellerAddress is { } address) col.Item().Text(address);
                });
                row.ConstantItem(220).AlignRight().Column(col =>
                {
                    col.Item().Text($"FACTURĂ {TypeLabel(invoice.Type)}").Bold().FontSize(14);
                    col.Item().Text($"Nr. {invoice.Number}");
                    col.Item().Text($"Data: {invoice.IssueDate.ToString("dd.MM.yyyy", Ro)}");
                    if (invoice.PeriodFrom is { } from && invoice.PeriodTo is { } to)
                        col.Item().Text($"Perioada: {from:dd.MM.yyyy} – {to:dd.MM.yyyy}");
                });
            });

            page.Content().PaddingVertical(16).Column(col =>
            {
                col.Item().Text("Cumpărător").SemiBold();
                col.Item().Text(invoice.BuyerName);
                if (invoice.BuyerFiscalCode is { } buyerIdno) col.Item().Text($"IDNO: {buyerIdno}");
                if (invoice.BuyerAddress is { } buyerAddress) col.Item().Text(buyerAddress);
                if (invoice.BuyerEmail is { } email) col.Item().Text(email);

                col.Item().PaddingTop(12).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(24);
                        c.RelativeColumn(5);
                        c.RelativeColumn(1);
                        c.RelativeColumn(2);
                        c.RelativeColumn(2);
                        c.RelativeColumn(2);
                    });

                    table.Header(h =>
                    {
                        foreach (var title in new[] { "#", "Descriere", "Cant.", "Fără TVA", $"TVA {invoice.VatRate:0.##}%", "Total" })
                        {
                            h.Cell().BorderBottom(1).PaddingBottom(4).Text(title).SemiBold();
                        }
                    });

                    var n = 1;
                    foreach (var line in invoice.Lines)
                    {
                        table.Cell().PaddingVertical(3).Text($"{n++}");
                        table.Cell().PaddingVertical(3).Text(line.Description);
                        table.Cell().PaddingVertical(3).AlignRight().Text(line.Quantity.ToString("0.##", Ro));
                        table.Cell().PaddingVertical(3).AlignRight().Text(Money(line.NetAmount));
                        table.Cell().PaddingVertical(3).AlignRight().Text(Money(line.VatAmount));
                        table.Cell().PaddingVertical(3).AlignRight().Text(Money(line.GrossAmount));
                    }
                });

                col.Item().PaddingTop(10).AlignRight().Column(totals =>
                {
                    totals.Item().Text($"Total fără TVA: {Money(invoice.TotalNet)} {invoice.Currency}");
                    totals.Item().Text($"TVA {invoice.VatRate:0.##}%: {Money(invoice.TotalVat)} {invoice.Currency}");
                    totals.Item().Text($"TOTAL: {Money(invoice.TotalGross)} {invoice.Currency}").Bold().FontSize(12);
                });

                if (invoice.Note is { } note) col.Item().PaddingTop(16).Text(note).Italic().FontColor(Colors.Grey.Darken2);
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.Span("Pagina ");
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        })).GeneratePdf();

    private static string TypeLabel(InvoiceType type) => type switch
    {
        InvoiceType.Rental => "– ÎNCHIRIERE",
        InvoiceType.ReturnFees => "– TAXE DUPĂ RETURNARE",
        InvoiceType.Penalty => "– PENALIZARE",
        InvoiceType.MonthlyB2B => "LUNARĂ (B2B)",
        _ => string.Empty
    };

    private static string Money(decimal amount) => amount.ToString("N2", Ro);
}
