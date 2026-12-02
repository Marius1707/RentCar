using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RentCar.Modules.Contracts.Application;
using RentCar.Modules.Contracts.Domain;

namespace RentCar.Modules.Contracts.Infrastructure;

/// <summary>Contract → PDF with QuestPDF (Community licence): terms, detailed price, conditions, signatures, addenda.</summary>
internal sealed class QuestPdfContractRenderer : IContractPdfRenderer
{
    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-MD");

    public byte[] Render(ContractPdfModel model)
    {
        var contract = model.Contract;
        var t = contract.Terms;
        string Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), model.TimeZone).ToString("dd.MM.yyyy HH:mm", Ro);

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(s => s.FontSize(10));

            page.Header().Row(row =>
            {
                row.RelativeItem().Column(col =>
                {
                    col.Item().Text(t.Company.Name).Bold().FontSize(14);
                    col.Item().Text($"IDNO: {t.Company.Idno}");
                    col.Item().Text($"{t.Company.Email} · {t.Company.Phone}");
                });
                row.ConstantItem(240).AlignRight().Column(col =>
                {
                    col.Item().Text("CONTRACT DE ÎNCHIRIERE AUTO").Bold().FontSize(13);
                    col.Item().Text($"Nr. {contract.Number}");
                    col.Item().Text($"Generat: {Local(contract.GeneratedAt)}");
                    col.Item().Text($"Versiunea {contract.CurrentVersion} · {StatusLabel(contract.Status)}");
                });
            });

            page.Content().PaddingVertical(14).Column(col =>
            {
                col.Spacing(5);

                Section(col, "1. Părțile");
                col.Item().Text($"Locator: {t.Company.Name}, IDNO {t.Company.Idno}.");
                col.Item().Text($"Locatar: {t.Customer.FullName}, {t.Customer.Email}{(t.Customer.Phone is { } phone ? ", " + phone : string.Empty)}.");
                if (t.Customer.LicenseCategory is { } category)
                {
                    col.Item().Text($"Permis de conducere: categoria {category}{(t.Customer.LicenseIssuedOn is { } issued ? $", eliberat la {issued.ToString("dd.MM.yyyy", Ro)}" : string.Empty)}.");
                }

                if (t.Corporate is { } corporate)
                {
                    col.Item().Text($"Client corporativ: {corporate.CompanyName}, IDNO {corporate.Idno}, contract-cadru nr. {corporate.FrameworkContractNumber}" +
                                    $"{(corporate.MonthlyBilling ? " (facturare lunară)" : string.Empty)}.");
                }

                Section(col, "2. Vehiculul");
                col.Item().Text($"{t.Vehicle.Make} {t.Vehicle.Model}, nr. {t.Vehicle.RegistrationNumber}, clasa {t.Vehicle.Class}, {t.Vehicle.FuelType}, {t.Vehicle.Transmission}, {t.Vehicle.Seats} locuri.");

                Section(col, "3. Perioada și locațiile");
                col.Item().Text($"Predare: {Local(t.Period.PickupAt)}, {t.Period.PickupLocation.Name} ({t.Period.PickupLocation.Address}).");
                col.Item().Text($"Returnare: {Local(t.Period.ReturnAt)}, {t.Period.ReturnLocation.Name} ({t.Period.ReturnLocation.Address}).");

                Section(col, "4. Prețul");
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(24);
                        c.RelativeColumn(6);
                        c.RelativeColumn(2);
                    });
                    table.Header(h =>
                    {
                        h.Cell().BorderBottom(1).PaddingBottom(3).Text("#").SemiBold();
                        h.Cell().BorderBottom(1).PaddingBottom(3).Text("Descriere").SemiBold();
                        h.Cell().BorderBottom(1).PaddingBottom(3).AlignRight().Text($"Suma ({t.Currency})").SemiBold();
                    });

                    var n = 1;
                    foreach (var line in t.PriceLines)
                    {
                        table.Cell().PaddingVertical(2).Text($"{n++}");
                        table.Cell().PaddingVertical(2).Text(line.Description);
                        table.Cell().PaddingVertical(2).AlignRight().Text(Money(line.Amount));
                    }
                });
                col.Item().AlignRight().Text($"Total închiriere: {Money(t.Total)} {t.Currency}").Bold();
                col.Item().AlignRight().Text($"Garanție (blocată la predare): {Money(t.Deposit)} {t.Currency}");
                col.Item().Text($"Extra-uri: {(t.Extras.Count == 0 ? "—" : string.Join(", ", t.Extras.Select(e => $"{e.Type} × {e.Quantity}")))}.");

                Section(col, "5. Termeni și condiții");
                col.Item().Text(t.Conditions).FontSize(9);

                Section(col, "6. Semnăturile locatarului");
                var own = contract.Signatures.Where(s => s.AddendumId is null).OrderBy(s => s.SignedAt).ToList();
                if (own.Count == 0) col.Item().Text("Nesemnat încă.").Italic();
                foreach (var signature in own) SignatureBlock(col, signature, model, Local);

                foreach (var addendum in contract.Addenda.OrderBy(a => a.Sequence))
                {
                    col.Item().PaddingTop(10).LineHorizontal(0.5f).LineColor(Colors.Grey.Medium);
                    col.Item().Text(addendum.Title).Bold().FontSize(11);
                    col.Item().Text($"Emis: {Local(addendum.IssuedAt)} · versiunea {addendum.FromVersion} → {addendum.ToVersion} · {AddendumStatusLabel(addendum.Status)}");
                    col.Item().Text(addendum.Description);
                    if (addendum.PriceChange != 0) col.Item().Text($"Diferență de preț: {Money(addendum.PriceChange)} {addendum.Currency}");

                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(2);
                            c.RelativeColumn(3);
                            c.RelativeColumn(3);
                        });
                        table.Header(h =>
                        {
                            h.Cell().BorderBottom(1).Text("Câmp").SemiBold();
                            h.Cell().BorderBottom(1).Text("Înainte").SemiBold();
                            h.Cell().BorderBottom(1).Text("După").SemiBold();
                        });
                        foreach (var change in addendum.Changes)
                        {
                            table.Cell().PaddingVertical(2).Text(change.Field).FontSize(9);
                            table.Cell().PaddingVertical(2).Text(change.Before ?? "—").FontSize(9);
                            table.Cell().PaddingVertical(2).Text(change.After ?? "—").FontSize(9);
                        }
                    });

                    foreach (var signature in contract.Signatures.Where(s => s.AddendumId == addendum.Id).OrderBy(s => s.SignedAt))
                    {
                        SignatureBlock(col, signature, model, Local);
                    }

                    col.Item().Text($"Amprenta actului adițional (SHA-256): {addendum.ContentHash}").FontSize(7).FontColor(Colors.Grey.Darken1);
                }

                col.Item().PaddingTop(12).Text($"Amprenta versiunii curente (SHA-256): {contract.ContentHash}").FontSize(7).FontColor(Colors.Grey.Darken1);
                if (contract.Status == RentalContractStatus.Voided)
                {
                    col.Item().Text($"ANULAT la {Local(contract.VoidedAt ?? contract.GeneratedAt)}: {contract.VoidReason}").Bold().FontColor(Colors.Red.Darken2);
                }
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span($"{contract.Number} · pagina ");
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        })).GeneratePdf();
    }

    private static void Section(ColumnDescriptor col, string title) => col.Item().PaddingTop(8).Text(title).SemiBold().FontSize(11);

    private static void SignatureBlock(ColumnDescriptor col, ContractSignature signature, ContractPdfModel model, Func<DateTime, string> local)
    {
        col.Item().Row(row =>
        {
            row.RelativeItem().Column(info =>
            {
                info.Item().Text(signature.Method == SignatureMethod.Otp ? "Confirmare prin cod OTP" : "Semnătură olografă (desenată la predare)").SemiBold();
                info.Item().Text($"{signature.SignerName} · {local(signature.SignedAt)} · IP {signature.IpAddress ?? "—"}").FontSize(9);
                info.Item().Text($"Versiunea {signature.Version}, SHA-256 {signature.ContentHash}").FontSize(7).FontColor(Colors.Grey.Darken1);
            });

            if (signature.Method == SignatureMethod.Handwritten)
            {
                var image = model.SignatureImages.TryGetValue(signature.Id, out var bytes) ? TryLoad(bytes) : null;
                if (image is not null)
                {
                    row.ConstantItem(160).Height(60).Image(image).FitArea();
                }
                else
                {
                    row.ConstantItem(160).AlignMiddle().Text("[imagine indisponibilă]").Italic().FontSize(8);
                }
            }
        });
    }

    private static Image? TryLoad(byte[] bytes)
    {
        try
        {
            return Image.FromBinaryData(bytes);
        }
        catch (Exception)
        {
            return null; // a corrupted PNG must not break the whole document
        }
    }

    private static string StatusLabel(RentalContractStatus status) => status switch
    {
        RentalContractStatus.Draft => "ciornă",
        RentalContractStatus.PendingSignature => "în curs de semnare",
        RentalContractStatus.Signed => "semnat",
        RentalContractStatus.Active => "în vigoare",
        RentalContractStatus.Closed => "încheiat",
        RentalContractStatus.Voided => "anulat",
        _ => status.ToString()
    };

    private static string AddendumStatusLabel(AddendumStatus status) => status switch
    {
        AddendumStatus.PendingSignature => "așteaptă semnătura",
        AddendumStatus.Signed => "semnat",
        AddendumStatus.NoSignatureRequired => "inclus în contract înainte de semnare",
        _ => status.ToString()
    };

    private static string Money(decimal amount) => amount.ToString("N2", Ro);
}
