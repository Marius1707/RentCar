using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain;

namespace RentCar.Modules.Inspections.Infrastructure;

/// <summary>Inspection report → PDF with QuestPDF (Community licence). The tree data comes from the InspectionReportVisitor.</summary>
internal sealed class QuestPdfInspectionRenderer : IInspectionPdfRenderer
{
    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-MD");

    public byte[] Render(InspectionPdfModel model)
    {
        var i = model.Inspection;
        var r = model.Report;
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
                    col.Item().Text(model.CompanyName).Bold().FontSize(14);
                    col.Item().Text(model.VehicleDescription);
                });
                row.ConstantItem(240).AlignRight().Column(col =>
                {
                    col.Item().Text($"RAPORT DE INSPECȚIE – {KindLabel(i.Kind)}").Bold().FontSize(12);
                    col.Item().Text($"Nr. {InspectionConfirmationService.Title(i)}");
                    col.Item().Text($"Început: {Local(i.StartedAt)}");
                    if (i.CompletedAt is { } completed) col.Item().Text($"Finalizat: {Local(completed)}");
                    col.Item().Text($"Stare: {StatusLabel(i.Status)}");
                });
            });

            page.Content().PaddingVertical(14).Column(col =>
            {
                col.Spacing(5);

                Section(col, "1. Citiri");
                col.Item().Text($"Kilometraj: {i.Mileage?.ToString("N0", Ro) ?? "—"} km · " +
                                $"{(i.EnergySource == EnergySource.Battery ? "Baterie" : "Combustibil")}: {i.FuelLevelPercent?.ToString() ?? "—"}% · " +
                                $"Curat: {(i.IsClean is null ? "—" : i.IsClean.Value ? "da" : "nu")}");
                if (i is ReturnInspection ret)
                {
                    col.Item().Text($"Față de predare: {(ret.DrivenKm is { } km ? $"{km} km parcurși" : "kilometraj de predare necunoscut")}" +
                                    $"{(ret.MissingFuelPercent > 0 ? $", lipsesc {ret.MissingFuelPercent}% combustibil" : string.Empty)}.");
                }

                if (i.Notes is { } notes) col.Item().Text($"Observații: {notes}").Italic();

                Section(col, "2. Checklist");
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(6);
                        c.RelativeColumn(2);
                        c.RelativeColumn(4);
                    });
                    foreach (var item in i.Checklist)
                    {
                        table.Cell().PaddingVertical(1).Text(item.Label).FontSize(9);
                        table.Cell().PaddingVertical(1).Text(ResultLabel(item.Result)).FontSize(9)
                            .FontColor(item.Result == ChecklistResult.NotOk ? Colors.Red.Darken2 : Colors.Black);
                        table.Cell().PaddingVertical(1).Text(item.Note ?? string.Empty).FontSize(8);
                    }
                });

                Section(col, $"3. Daune pe zone ({r.TotalDamages} în total, {r.NewDamages} noi, gravitate maximă {r.MaxSeverity}/5)");
                foreach (var zone in r.Zones)
                {
                    col.Item().Text($"{zone.Zone}: {(zone.DamageCount == 0 ? "fără daune" : $"{zone.DamageCount} daune, gravitate maximă {zone.MaxSeverity}/5")}")
                        .SemiBold().FontSize(9);
                    foreach (var component in zone.Components)
                    {
                        foreach (var damage in component.Damages)
                        {
                            col.Item().PaddingLeft(12).Text(
                                $"{component.Component} – {damage.Type}, {damage.Severity}/5: {damage.Description}" +
                                $"{(damage.IsNew ? "  [NOUĂ]" : "  [preexistentă]")}{(damage.PhotoCount > 0 ? $"  ({damage.PhotoCount} poze)" : string.Empty)}")
                                .FontSize(9).FontColor(damage.IsNew ? Colors.Red.Darken2 : Colors.Black);
                        }
                    }
                }

                if (model.Cases.Count > 0)
                {
                    Section(col, "4. Cazuri de daună");
                    foreach (var c in model.Cases)
                    {
                        col.Item().Text($"{c.Description} — {CaseLabel(c.Status)}; sugerat {Money(c.SuggestedCost)}, " +
                                        $"estimat {(c.EstimatedCost is { } e ? Money(e) : "—")}, aprobat {(c.ApprovedAmount is { } a ? Money(a) : "—")}, " +
                                        $"de plată client {Money(c.ClientCharge)} {c.Currency}{(c.CoveredByInsurance ? " (asigurare extinsă)" : string.Empty)}")
                            .FontSize(9);
                    }
                }

                Section(col, "Confirmarea clientului");
                if (i.Confirmation is { } confirmation)
                {
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(info =>
                        {
                            info.Item().Text(confirmation.Method == DocumentSignatureMethod.Otp ? "Confirmat prin cod OTP" : "Semnătură olografă").SemiBold();
                            info.Item().Text($"{confirmation.SignerName} · {Local(confirmation.SignedAt)} · IP {confirmation.IpAddress ?? "—"}").FontSize(9);
                        });
                        if (model.ConfirmationImage is { } bytes && TryLoad(bytes) is { } image)
                        {
                            row.ConstantItem(160).Height(60).Image(image).FitArea();
                        }
                    });
                }
                else
                {
                    col.Item().Text(i.CustomerId is null ? "Nu se aplică (inspecție de mentenanță)." : "Neconfirmat încă.").Italic();
                }

                if (i.ContentHash is { } hash)
                {
                    col.Item().PaddingTop(10).Text($"Amprenta raportului (SHA-256): {hash}").FontSize(7).FontColor(Colors.Grey.Darken1);
                }
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span($"{InspectionConfirmationService.Title(i)} · pagina ");
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        })).GeneratePdf();
    }

    private static void Section(ColumnDescriptor col, string title) => col.Item().PaddingTop(8).Text(title).SemiBold().FontSize(11);

    private static Image? TryLoad(byte[] bytes)
    {
        try
        {
            return Image.FromBinaryData(bytes);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string KindLabel(InspectionKind kind) => kind switch
    {
        InspectionKind.Pickup => "PREDARE",
        InspectionKind.Return => "RETURNARE",
        InspectionKind.Maintenance => "MENTENANȚĂ",
        _ => kind.ToString()
    };

    private static string StatusLabel(InspectionStatus status) => status switch
    {
        InspectionStatus.Draft => "ciornă",
        InspectionStatus.Completed => "finalizată",
        InspectionStatus.ConfirmedByClient => "confirmată de client",
        _ => status.ToString()
    };

    private static string ResultLabel(ChecklistResult result) => result switch
    {
        ChecklistResult.Ok => "OK",
        ChecklistResult.NotOk => "Neconform",
        ChecklistResult.NotApplicable => "N/A",
        _ => "neverificat"
    };

    private static string CaseLabel(DamageCaseStatus status) => status switch
    {
        DamageCaseStatus.Open => "deschis",
        DamageCaseStatus.Estimated => "estimat de mecanic",
        DamageCaseStatus.Approved => "aprobat",
        DamageCaseStatus.Charged => "taxat",
        DamageCaseStatus.Waived => "anulat",
        _ => status.ToString()
    };

    private static string Money(decimal amount) => amount.ToString("N2", Ro);
}
