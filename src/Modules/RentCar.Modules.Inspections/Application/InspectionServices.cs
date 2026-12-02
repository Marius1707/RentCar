using Microsoft.Extensions.Logging;
using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Inspections.Domain.Tree;
using RentCar.Shared.Auth;
using RentCar.Shared.Events;
using RentCar.Shared.Files;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Inspections.Application;

/// <summary>
/// The real <see cref="IInspectionService"/> for Booking's RentalFacade (replaces the stub; not behind the proxy).
/// Uses the inspection done through the API if there is one (a Draft is completed now, with the facade's readings if it
/// has none); otherwise creates a quick one. A return with undecided damage cases blocks FinishRental.
/// </summary>
internal sealed class InspectionService(
    IInspectionsRepository repository,
    InspectionWorkflow workflow,
    ILogger<InspectionService> logger) : IInspectionService
{
    public async Task<Result<InspectionReport>> PerformPickupInspectionAsync(Guid bookingId, Guid vehicleId, VehicleCondition condition, CancellationToken cancellationToken = default)
    {
        var inspection = await CompletedAsync(bookingId, InspectionKind.Pickup, condition, cancellationToken);
        return inspection.IsFailure ? inspection.Error : inspection.Value.ToReport([]);
    }

    public async Task<Result<InspectionReport>> PerformReturnInspectionAsync(Guid bookingId, Guid vehicleId, Guid pickupInspectionId, VehicleCondition condition, CancellationToken cancellationToken = default)
    {
        var inspection = await CompletedAsync(bookingId, InspectionKind.Return, condition, cancellationToken);
        if (inspection.IsFailure) return inspection.Error;

        var cases = await repository.ListCasesForInspectionAsync(inspection.Value.Id, cancellationToken);
        var pending = cases.Count(c => !c.IsDecided);
        if (pending > 0) return InspectionErrors.DamageCasesPending(pending);

        // Approved cases carry the client charge (0 when covered by the full insurance); waived ones charge nothing.
        return inspection.Value.ToReport(cases.Where(c => c.Status != DamageCaseStatus.Waived).Select(c => c.ToFinding()).ToList());
    }

    private async Task<Result<Inspection>> CompletedAsync(Guid bookingId, InspectionKind kind, VehicleCondition condition, CancellationToken cancellationToken)
    {
        var inspection = await repository.GetForBookingAsync(bookingId, kind, cancellationToken);
        if (inspection is { Status: not InspectionStatus.Draft }) return inspection;

        if (inspection is null)
        {
            var quick = await workflow.CreateQuickAsync(kind, bookingId, condition, cancellationToken);
            if (quick.IsFailure) return quick.Error;
            inspection = quick.Value;
            logger.LogInformation("Quick {Kind} inspection {InspectionId} for booking {BookingId}", kind, inspection.Id, bookingId);
        }
        else if (inspection.Mileage is null)
        {
            var read = inspection.RecordReadings(condition.Mileage, condition.FuelLevelPercent, condition.IsClean, condition.Notes);
            if (read.IsFailure) return read.Error;
        }

        var completed = await workflow.CompleteAsync(inspection, cancellationToken);
        if (completed.IsFailure) return completed.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : inspection;
    }
}

/// <summary>
/// The Shared <see cref="IMaintenanceInspectionService"/> for Maintenance's quality check: a technical inspection made by
/// the <see cref="Domain.Creation.MaintenanceInspectionCreator"/> (FACTORY METHOD), completed by the mechanic in this module.
/// </summary>
internal sealed class MaintenanceInspectionService(IInspectionsRepository repository, InspectionWorkflow workflow) : IMaintenanceInspectionService
{
    public async Task<Result<Guid>> StartAsync(Guid vehicleId, string reason, CancellationToken cancellationToken = default)
    {
        var created = await workflow.CreateAsync(new CreateInspectionRequest(InspectionKind.Maintenance, null, vehicleId, reason), cancellationToken);
        return created.IsFailure ? created.Error : created.Value.Id;
    }

    public async Task<MaintenanceInspectionInfo?> GetAsync(Guid inspectionId, CancellationToken cancellationToken = default) =>
        await repository.GetAsync(inspectionId, cancellationToken) is MaintenanceInspection inspection
            ? new MaintenanceInspectionInfo(inspection.Id, inspection.VehicleId, inspection.Status != InspectionStatus.Draft, inspection.Mileage,
                inspection.Checklist.Where(c => c.Result == ChecklistResult.NotOk).Select(c => c.Note is null ? c.Label : $"{c.Label}: {c.Note}").ToList())
            : null;
}

/// <summary>Damage cases: the mechanic estimates, the operator approves or waives.</summary>
public sealed class DamageCaseService(IInspectionsRepository repository, ICurrentUser currentUser, IClock clock)
{
    public Task<Result<DamageCase>> EstimateAsync(Guid caseId, EstimateRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(caseId, c => c.Estimate(request.Amount, request.Note, currentUser.UserId, clock.UtcNow, request.PartsCost, request.LaborCost), cancellationToken);

    public Task<Result<DamageCase>> ApproveAsync(Guid caseId, ApproveRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(caseId, c => c.Approve(request.Amount, currentUser.UserId, clock.UtcNow), cancellationToken);

    public Task<Result<DamageCase>> WaiveAsync(Guid caseId, WaiveRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(caseId, c => c.Waive(request.Reason, currentUser.UserId, clock.UtcNow), cancellationToken);

    private async Task<Result<DamageCase>> ChangeAsync(Guid caseId, Func<DamageCase, Result> change, CancellationToken cancellationToken)
    {
        var damageCase = await repository.GetCaseAsync(caseId, cancellationToken);
        if (damageCase is null) return InspectionErrors.CaseNotFound(caseId);

        var changed = change(damageCase);
        if (changed.IsFailure) return changed.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : damageCase;
    }
}

/// <summary>
/// The client confirms the completed report with an OTP or a drawn signature — through the Contracts signing
/// mechanism (<see cref="IDocumentSigningService"/> in Shared), on the report's content hash.
/// </summary>
public sealed class InspectionConfirmationService(
    IInspectionsRepository repository,
    IDocumentSigningService signing,
    ICustomerDirectory customers,
    ICurrentUser currentUser)
{
    public const string DocumentType = "InspectionReport";

    public async Task<Result<DocumentOtpSent>> RequestOtpAsync(Guid id, ConfirmationOtpRequest request, CancellationToken cancellationToken = default)
    {
        var target = await TargetAsync(id, cancellationToken);
        if (target.IsFailure) return target.Error;

        var (_, document, signer) = target.Value;
        return await signing.SendOtpAsync(document, signer, request.Channel, cancellationToken);
    }

    public async Task<Result<Inspection>> ConfirmWithOtpAsync(Guid id, ConfirmWithOtpRequest request, SigningOrigin origin, CancellationToken cancellationToken = default)
    {
        var target = await TargetAsync(id, cancellationToken);
        if (target.IsFailure) return target.Error;

        var (inspection, document, signer) = target.Value;
        var signed = await signing.SignWithOtpAsync(document, signer, request.ChallengeId, request.Code, origin, cancellationToken);
        return signed.IsFailure ? signed.Error : await ConfirmAsync(inspection, signed.Value, cancellationToken);
    }

    public async Task<Result<Inspection>> ConfirmHandwrittenAsync(Guid id, ConfirmHandwrittenRequest request, SigningOrigin origin, CancellationToken cancellationToken = default)
    {
        var target = await TargetAsync(id, cancellationToken);
        if (target.IsFailure) return target.Error;

        var (inspection, document, signer) = target.Value;
        var signed = await signing.SignHandwrittenAsync(document, signer, request.ImageBase64, origin, cancellationToken);
        return signed.IsFailure ? signed.Error : await ConfirmAsync(inspection, signed.Value, cancellationToken);
    }

    public SigningOrigin Origin(string? ipAddress, string? userAgent) => new(currentUser.UserId, ipAddress, userAgent);

    /// <summary>One-word title, used in the OTP message (e.g. INSP-01A2B3C4).</summary>
    public static string Title(Inspection inspection) => $"INSP-{inspection.Id.ToString("N")[^8..].ToUpperInvariant()}";

    private async Task<Result<Inspection>> ConfirmAsync(Inspection inspection, DocumentSignatureInfo signature, CancellationToken cancellationToken)
    {
        var confirmed = inspection.ConfirmByClient(new ClientConfirmation(
            signature.SignatureId, signature.Method, signature.SignerName, signature.SignedAt, signature.ContentHash, signature.IpAddress, signature.ImageKey));
        if (confirmed.IsFailure) return confirmed.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : inspection;
    }

    private async Task<Result<(Inspection Inspection, DocumentToSign Document, DocumentSigner Signer)>> TargetAsync(Guid id, CancellationToken cancellationToken)
    {
        var inspection = await repository.GetAsync(id, cancellationToken);
        if (inspection is null) return InspectionErrors.NotFound(id);
        if (inspection.CustomerId is not { } customerId) return InspectionErrors.NoClient;
        if (inspection.Status == InspectionStatus.ConfirmedByClient) return InspectionErrors.AlreadyConfirmed;
        if (inspection.Status != InspectionStatus.Completed || inspection.ContentHash is null) return InspectionErrors.NotCompleted;

        var customer = await customers.GetCustomerAsync(customerId, cancellationToken);
        if (customer is null) return InspectionErrors.NoClient;

        return (inspection,
            new DocumentToSign(DocumentType, inspection.Id, Title(inspection), inspection.ContentHash),
            new DocumentSigner(customer.UserId, customer.FullName, customer.Email, customer.Phone));
    }
}

/// <summary>The inspection report as PDF (data collected from the tree by the <see cref="InspectionReportVisitor"/>).</summary>
public sealed class InspectionReportService(
    IInspectionsRepository repository,
    IInspectionPdfRenderer renderer,
    IPartnerDirectory partners,
    IFleetDirectory fleet,
    IFileStorage files,
    IClock clock)
{
    public async Task<Result<InspectionPdf>> RenderAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var inspection = await repository.GetAsync(id, cancellationToken);
        if (inspection is null) return InspectionErrors.NotFound(id);

        var visitor = new InspectionReportVisitor();
        inspection.Tree().Accept(visitor);

        var company = (await partners.GetPartnerAsync(inspection.PartnerId, cancellationToken))?.Name ?? string.Empty;
        var vehicle = await fleet.GetVehicleAsync(inspection.VehicleId, cancellationToken);
        var image = inspection.Confirmation?.ImageKey is { } key ? await files.ReadAsync(key, cancellationToken) : null;
        var cases = await repository.ListCasesForInspectionAsync(inspection.Id, cancellationToken);

        var content = renderer.Render(new InspectionPdfModel(
            inspection, visitor.Result(), cases, company,
            vehicle is null ? inspection.VehicleId.ToString() : $"{vehicle.Make} {vehicle.Model} ({vehicle.RegistrationNumber})",
            image, clock.TimeZone));
        return new InspectionPdf($"{InspectionConfirmationService.Title(inspection)}.pdf", content);
    }
}

/// <summary>Booking closed (FinishRental charged the approved amounts) → its damage cases are settled. Idempotent.</summary>
public sealed class BookingCompletedHandler(
    IInspectionsRepository repository,
    IClock clock,
    ILogger<BookingCompletedHandler> logger) : IDomainEventHandler<BookingRentalCompletedIntegrationEvent>
{
    public async Task HandleAsync(BookingRentalCompletedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var inspection = await repository.GetForBookingAsync(e.BookingId, InspectionKind.Return, cancellationToken);
        if (inspection is null) return;

        var cases = await repository.ListCasesForInspectionAsync(inspection.Id, cancellationToken);
        foreach (var damageCase in cases)
        {
            var settled = damageCase.MarkSettled(clock.UtcNow);
            if (settled.IsFailure) logger.LogWarning("Damage case {CaseId} of booking {BookingId} not settled: {Error}", damageCase.Id, e.BookingId, settled.Error.Message);
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            throw new InvalidOperationException($"Damage cases of booking {e.BookingId} not saved: {saved.Error.Message}"); // the outbox retries
        }
    }
}
