using RentCar.Modules.Payments.Application.Invoicing;
using RentCar.Modules.Payments.Domain.Invoicing;

namespace RentCar.Tests.Payments;

public sealed class InvoiceBuilderTests
{
    private static readonly Guid PartnerId = Guid.NewGuid();
    private static readonly InvoiceParty Seller = new("Auto Rent SRL", "1003600012345", "Chișinău", "office@autorent.md");
    private static readonly InvoiceParty Buyer = new("Ion Popescu", null, null, "ion@mail.md");

    private static InvoiceBuilder Builder(decimal vat = 20m, bool included = true) =>
        new InvoiceBuilder()
            .ForPartner(PartnerId, Seller)
            .WithNumber("AUTO-2026-000001", 2026, 1)
            .OfType(InvoiceType.Rental)
            .IssuedAt(DateTime.UtcNow, new DateOnly(2026, 11, 26))
            .BilledTo(Buyer)
            .WithVat(vat, included);

    private static InvoiceHeader Header(string number = "AUTO-2026-000007") =>
        new(PartnerId, Seller, Buyer, number, 2026, 7, DateTime.UtcNow, new DateOnly(2026, 11, 26), "MDL", 20m, true, Guid.NewGuid());

    [Fact]
    public void Vat_is_extracted_from_vat_inclusive_prices()
    {
        var invoice = Builder().AddLine("3 zile × 400.00", 1, 1200m).Build().Value;

        var line = Assert.Single(invoice.Lines);
        Assert.Equal(1000m, line.NetAmount);
        Assert.Equal(200m, line.VatAmount);
        Assert.Equal(1200m, line.GrossAmount);
        Assert.Equal((1000m, 200m, 1200m), (invoice.TotalNet, invoice.TotalVat, invoice.TotalGross));
    }

    [Fact]
    public void Vat_is_added_on_top_of_net_prices()
    {
        var invoice = Builder(included: false).AddLine("Serviciu", 2, 500m).Build().Value;

        Assert.Equal((1000m, 200m, 1200m), (invoice.TotalNet, invoice.TotalVat, invoice.TotalGross));
    }

    [Fact]
    public void Vat_rate_is_configurable()
    {
        var invoice = Builder(vat: 8m).AddLine("Linie", 1, 108m).Build().Value;

        Assert.Equal((100m, 8m), (invoice.TotalNet, invoice.TotalVat));
        Assert.Equal(8m, invoice.VatRate);
    }

    [Fact]
    public void Totals_are_the_exact_sum_of_lines_rounded_to_cents_and_discounts_are_negative_lines()
    {
        var invoice = Builder()
            .AddLine("3 zile × 400.00", 1, 1200m)
            .AddLine("Reducere durată (−10%)", 1, -120m)
            .AddLine("GPS: 3 zile × 25.00", 1, 75m)
            .AddLine("Cod promo (−10%)", 1, -115.55m)
            .Build().Value;

        Assert.Equal(1039.45m, invoice.TotalGross);
        Assert.Equal(invoice.Lines.Sum(l => l.NetAmount), invoice.TotalNet);
        Assert.Equal(invoice.Lines.Sum(l => l.VatAmount), invoice.TotalVat);
        Assert.Equal(invoice.TotalGross, invoice.TotalNet + invoice.TotalVat);
        Assert.All(invoice.Lines, l => Assert.Equal(l.NetAmount, Math.Round(l.NetAmount, 2)));
    }

    [Theory]
    [InlineData("seller")]
    [InlineData("buyer")]
    [InlineData("number")]
    [InlineData("lines")]
    public void Incomplete_invoice_is_rejected(string missing)
    {
        var builder = new InvoiceBuilder().OfType(InvoiceType.Penalty).WithVat(20, true);
        if (missing != "seller") builder.ForPartner(PartnerId, Seller);
        if (missing != "buyer") builder.BilledTo(Buyer);
        if (missing != "number") builder.WithNumber("X-2026-000001", 2026, 1);
        if (missing != "lines") builder.AddLine("Penalizare", 1, 100m);

        Assert.Equal("Payments.Invoice.Incomplete", builder.Build().Error.Code);
    }

    // ---- Director: one recipe per invoice type ----

    [Fact]
    public void Director_builds_each_invoice_type()
    {
        var director = new InvoiceDirector();
        var bookingId = Guid.NewGuid();
        var from = new DateOnly(2026, 7, 10);

        var rental = director.BuildRentalInvoice(Header(), bookingId, from, from.AddDays(3), [new("3 zile × 400.00", 1200m), new("Reducere", -120m)]).Value;
        var fees = director.BuildReturnFeesInvoice(Header(), bookingId, [new("Combustibil lipsă: 10%", 150m), new("Curățare", 250m)]).Value;
        var penalty = director.BuildPenaltyInvoice(Header(), bookingId, "Penalizare anulare", 600m).Value;
        var monthly = director.BuildMonthlyB2BInvoice(Header(), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), "FC-7",
            [(bookingId, new InvoiceItem("3 zile × 400.00", 1200m)), (Guid.NewGuid(), new InvoiceItem("Curățare", 250m))]).Value;

        Assert.Equal((InvoiceType.Rental, 1080m, bookingId), (rental.Type, rental.TotalGross, rental.BookingId!.Value));
        Assert.Equal((from, from.AddDays(3)), (rental.PeriodFrom!.Value, rental.PeriodTo!.Value));
        Assert.Equal((InvoiceType.ReturnFees, 400m), (fees.Type, fees.TotalGross));
        Assert.Equal((InvoiceType.Penalty, 600m), (penalty.Type, penalty.TotalGross));
        Assert.StartsWith("Penalizare anulare – rezervarea", penalty.Lines.Single().Description);
        Assert.Equal((InvoiceType.MonthlyB2B, 1450m, 2), (monthly.Type, monthly.TotalGross, monthly.Lines.Count));
        Assert.Null(monthly.BookingId);
        Assert.Contains("FC-7", monthly.Note);
        Assert.All(monthly.Lines, l => Assert.StartsWith("Rez. ", l.Description));
    }

    // ---- Numbering ----

    [Theory]
    [InlineData("Auto Rent SRL", "AUTO")]
    [InlineData("Ștefan-Cel-Mare Rent", "STEFAN")]
    [InlineData("  ", "INV")]
    [InlineData("Supercalifragilistic SRL", "SUPERCALIF")]
    public void Invoice_prefix_comes_from_the_company_name(string name, string prefix) =>
        Assert.Equal(prefix, InvoiceSequence.PrefixFrom(name));

    [Fact]
    public async Task Numbers_are_sequential_per_company_and_year()
    {
        var repository = new InMemoryPaymentsRepository();
        var numbers = new InvoiceNumberGenerator(repository);
        var other = Guid.NewGuid();

        Assert.Equal(("AUTO-2026-000001", 1), await numbers.NextAsync(PartnerId, "Auto Rent SRL", 2026, default));
        Assert.Equal(("AUTO-2026-000002", 2), await numbers.NextAsync(PartnerId, "Auto Rent SRL", 2026, default));
        Assert.Equal(("RENT-2026-000001", 1), await numbers.NextAsync(other, "Rent Moldova", 2026, default));
        Assert.Equal(("AUTO-2027-000001", 1), await numbers.NextAsync(PartnerId, "Auto Rent SRL", 2027, default));
    }

    [Fact]
    public void Pdf_is_generated()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var invoice = Builder().AddLine("3 zile × 400.00 — închiriere", 1, 1200m).WithNote("Mulțumim!").Build().Value;

        var pdf = new RentCar.Modules.Payments.Infrastructure.QuestPdfInvoiceRenderer().Render(invoice);

        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
