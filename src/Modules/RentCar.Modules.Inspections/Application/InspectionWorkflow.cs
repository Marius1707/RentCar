using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Inspections.Domain.Creation;
using RentCar.Modules.Inspections.Domain.Tree;
using RentCar.Shared.Auth;
using RentCar.Shared.Files;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Inspections.Application;

/// <summary>
/// Life of an inspection: created by the creator of its kind (FACTORY METHOD), filled in as a Draft (readings,
/// checklist, damages with photos), completed — a return is compared with the pickup (NewDamageDetectionVisitor) and
/// every new damage opens a damage case with a cost suggested by the DamageCostEstimationVisitor.
/// </summary>
public sealed class InspectionWorkflow(
    IInspectionsRepository repository,
    InspectionCreatorProvider creators,
    DamageRateCardProvider rateCards,
    IBookingDirectory bookings,
    IFleetDirectory fleet,
    IFileStorage files,
    ICurrentUser currentUser,
    IClock clock,
    IOptions<InspectionsOptions> options,
    ILogger<InspectionWorkflow> logger)
{
    private InspectionsOptions Options => options.Value;

    public async Task<Result<Inspection>> CreateAsync(CreateInspectionRequest request, CancellationToken cancellationToken = default)
    {
        var prepared = await PrepareAsync(request, cancellationToken);
        if (prepared.IsFailure) return prepared.Error;

        var inspection = creators.For(request.Kind).CreateInspection(prepared.Value, clock.UtcNow);
        repository.Add(inspection);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : inspection;
    }

    /// <summary>Company of the inspection that would be created (for the tenant check before creating it).</summary>
    public async Task<Guid?> PartnerOfAsync(CreateInspectionRequest request, CancellationToken cancellationToken = default)
    {
        if (request.BookingId is { } bookingId) return (await bookings.GetBookingAsync(bookingId, cancellationToken))?.PartnerId;
        if (request.VehicleId is { } vehicleId) return (await fleet.GetVehicleAsync(vehicleId, cancellationToken))?.PartnerId;
        return null;
    }

    public Task<Result<Inspection>> RecordReadingsAsync(Guid id, ReadingsRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, i => i.RecordReadings(request.Mileage, request.FuelLevelPercent, request.IsClean, request.Notes), cancellationToken);

    public Task<Result<Inspection>> AnswerChecklistAsync(Guid id, ChecklistRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, i =>
        {
            foreach (var answer in request.Items)
            {
                var answered = i.AnswerChecklist(answer.Code, answer.Result, answer.Note);
                if (answered.IsFailure) return answered;
            }

            return Result.Success();
        }, cancellationToken);

    public async Task<Result<Inspection>> AddDamageAsync(Guid id, AddDamageRequest request, CancellationToken cancellationToken = default)
    {
        var inspection = await repository.GetAsync(id, cancellationToken);
        if (inspection is null) return InspectionErrors.NotFound(id);
        if (inspection.Status != InspectionStatus.Draft) return InspectionErrors.NotEditable(inspection.Status);

        var stored = await StorePhotosAsync(inspection.Id, request.Photos, cancellationToken);
        if (stored.IsFailure) return stored.Error;
        var keys = stored.Value;

        var added = inspection.AddDamage(request.Zone, request.Component, request.Type, request.Severity, request.Description, keys, clock.UtcNow);
        var saved = added.IsSuccess ? await repository.SaveChangesAsync(cancellationToken) : Result.Failure(added.Error);
        if (saved.IsFailure)
        {
            foreach (var key in keys) await files.DeleteAsync(key, cancellationToken);
            return saved.Error;
        }

        return inspection;
    }

    /// <summary>
    /// A damage found on the returned car after the booking was closed: added to the return inspection as a late damage,
    /// with its own damage case. Approved, it is invoiced separately to the client (Payments), since the deposit is gone.
    /// </summary>
    public async Task<Result<DamageCase>> ReportLateDamageAsync(Guid id, AddDamageRequest request, CancellationToken cancellationToken = default)
    {
        var inspection = await repository.GetAsync(id, cancellationToken);
        if (inspection is null) return InspectionErrors.NotFound(id);
        if (inspection.Kind != InspectionKind.Return) return InspectionErrors.LateDamageOnlyOnReturn;
        if (inspection.Status == InspectionStatus.Draft) return InspectionErrors.NotCompleted;

        var booking = inspection.BookingId is { } bookingId ? await bookings.GetBookingAsync(bookingId, cancellationToken) : null;
        if (booking is null || booking.Status != "Completed") return InspectionErrors.BookingNotClosed;

        var stored = await StorePhotosAsync(inspection.Id, request.Photos, cancellationToken);
        if (stored.IsFailure) return stored.Error;

        var damage = inspection.AddLateDamage(request.Zone, request.Component, request.Type, request.Severity, request.Description, stored.Value, clock.UtcNow);
        if (damage.IsFailure)
        {
            foreach (var key in stored.Value) await files.DeleteAsync(key, cancellationToken);
            return damage.Error;
        }

        var (rates, _) = await rateCards.GetAsync(inspection.PartnerId, cancellationToken);
        var estimation = new DamageCostEstimationVisitor(rates, d => d.DamageId == damage.Value.Id);
        inspection.Tree().Accept(estimation);

        var damageCase = DamageCase.OpenLate(inspection, damage.Value, estimation.Total, rates.Currency, booking.HasFullInsurance, clock.UtcNow);
        repository.Add(damageCase);

        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;

        logger.LogInformation("Late damage on inspection {InspectionId} (booking {BookingId}): case {CaseId}, suggested {Cost} {Currency}",
            inspection.Id, booking.BookingId, damageCase.Id, estimation.Total, rates.Currency);
        return damageCase;
    }

    private async Task<Result<IReadOnlyList<string>>> StorePhotosAsync(Guid inspectionId, IReadOnlyList<string>? photos, CancellationToken cancellationToken)
    {
        photos ??= [];
        if (photos.Count > Options.MaxPhotosPerDamage) return InspectionErrors.TooManyPhotos(Options.MaxPhotosPerDamage);

        var decoded = new List<(byte[] Bytes, string ContentType, string Extension)>();
        foreach (var photo in photos)
        {
            var image = ImageDecoding.DecodePhoto(photo, Options.MaxPhotoKb);
            if (image.IsFailure) return image.Error;
            decoded.Add(image.Value);
        }

        var keys = new List<string>();
        foreach (var (bytes, contentType, extension) in decoded)
        {
            keys.Add((await files.SaveAsync(PhotoFolder, $"{inspectionId:N}.{extension}", contentType, bytes, cancellationToken)).Key);
        }

        return keys;
    }

    public Task<Result<Inspection>> RemoveDamageAsync(Guid id, Guid damageId, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, i => i.RemoveDamage(damageId), cancellationToken);

    public async Task<Result<Inspection>> AddPhotoAsync(Guid id, Guid damageId, PhotoRequest request, CancellationToken cancellationToken = default)
    {
        var image = ImageDecoding.DecodePhoto(request.ImageBase64, Options.MaxPhotoKb);
        if (image.IsFailure) return image.Error;

        var inspection = await repository.GetAsync(id, cancellationToken);
        if (inspection is null) return InspectionErrors.NotFound(id);
        if (inspection.Status != InspectionStatus.Draft) return InspectionErrors.NotEditable(inspection.Status);
        if (inspection.FindDamage(damageId) is null) return InspectionErrors.DamageNotFound(damageId);

        var stored = await files.SaveAsync(PhotoFolder, $"{inspection.Id:N}.{image.Value.Extension}", image.Value.ContentType, image.Value.Bytes, cancellationToken);
        var added = inspection.AddDamagePhoto(damageId, stored.Key, Options.MaxPhotosPerDamage);
        var saved = added.IsSuccess ? await repository.SaveChangesAsync(cancellationToken) : added;
        if (saved.IsFailure)
        {
            await files.DeleteAsync(stored.Key, cancellationToken);
            return saved.Error;
        }

        return inspection;
    }

    public async Task<Result<InspectionPhoto>> GetPhotoAsync(Guid id, Guid damageId, int index, CancellationToken cancellationToken = default)
    {
        var inspection = await repository.GetAsync(id, cancellationToken);
        if (inspection is null) return InspectionErrors.NotFound(id);
        var damage = inspection.FindDamage(damageId);
        if (damage is null) return InspectionErrors.DamageNotFound(damageId);
        if (index < 0 || index >= damage.Photos.Count) return InspectionErrors.PhotoNotFound(index);

        var key = damage.Photos[index];
        var bytes = await files.ReadAsync(key, cancellationToken);
        return bytes is null
            ? InspectionErrors.PhotoNotFound(index)
            : new InspectionPhoto(key.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg", bytes);
    }

    public async Task<Result<Inspection>> CompleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var inspection = await repository.GetAsync(id, cancellationToken);
        if (inspection is null) return InspectionErrors.NotFound(id);

        var completed = await CompleteAsync(inspection, cancellationToken);
        if (completed.IsFailure) return completed.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : inspection;
    }

    /// <summary>
    /// Completes a tracked inspection (not saved). A return is compared with its pickup and each new damage gets a
    /// damage case; with FullInsurance the case is marked as covered (the client will pay nothing).
    /// </summary>
    internal async Task<Result> CompleteAsync(Inspection inspection, CancellationToken cancellationToken)
    {
        IReadOnlySet<Guid> newDamageIds = new HashSet<Guid>();
        if (inspection is ReturnInspection ret)
        {
            var detection = new NewDamageDetectionVisitor(await PickupTreeAsync(ret, cancellationToken));
            inspection.Tree().Accept(detection);
            newDamageIds = detection.NewDamageIds;
        }

        var completed = inspection.Complete(newDamageIds, Options.SevereDamageSeverity, currentUser.UserId, clock.UtcNow);
        if (completed.IsFailure) return completed;

        if (newDamageIds.Count > 0)
        {
            var (rates, _) = await rateCards.GetAsync(inspection.PartnerId, cancellationToken);
            var estimation = new DamageCostEstimationVisitor(rates, d => newDamageIds.Contains(d.DamageId));
            inspection.Tree().Accept(estimation);

            var booking = inspection.BookingId is { } bookingId ? await bookings.GetBookingAsync(bookingId, cancellationToken) : null;
            foreach (var line in estimation.Lines)
            {
                repository.Add(DamageCase.Open(inspection, inspection.FindDamage(line.DamageId)!, line.Cost, rates.Currency, booking?.HasFullInsurance == true, clock.UtcNow));
            }

            logger.LogInformation("Inspection {InspectionId}: {Count} new damage(s), suggested {Total} {Currency}; damage cases opened",
                inspection.Id, newDamageIds.Count, estimation.Total, rates.Currency);
        }

        return Result.Success();
    }

    /// <summary>The damages found at return that were not there at pickup, with the suggested cost and their cases.</summary>
    public async Task<Result<NewDamagesDto>> GetNewDamagesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var inspection = await repository.GetAsync(id, cancellationToken);
        if (inspection is null) return InspectionErrors.NotFound(id);
        if (inspection is not ReturnInspection ret) return new NewDamagesDto(id, null, [], 0m, "MDL");

        // Draft: live comparison; Completed: the damages marked new at completion.
        IReadOnlyCollection<Guid> newIds;
        if (inspection.Status == InspectionStatus.Draft)
        {
            var detection = new NewDamageDetectionVisitor(await PickupTreeAsync(ret, cancellationToken));
            inspection.Tree().Accept(detection);
            newIds = detection.NewDamageIds;
        }
        else
        {
            newIds = inspection.NewDamages.Select(d => d.Id).ToHashSet();
        }

        var (rates, _) = await rateCards.GetAsync(inspection.PartnerId, cancellationToken);
        var estimation = new DamageCostEstimationVisitor(rates, d => newIds.Contains(d.DamageId));
        inspection.Tree().Accept(estimation);
        var cases = (await repository.ListCasesForInspectionAsync(id, cancellationToken)).ToDictionary(c => c.DamageId);

        return new NewDamagesDto(id, ret.PickupInspectionId,
            estimation.Lines.Select(l => new NewDamageDto(l.DamageId, l.Zone, l.Component, l.Type, l.Severity, l.Description, l.Cost,
                cases.GetValueOrDefault(l.DamageId)?.Id, cases.GetValueOrDefault(l.DamageId)?.Status)).ToList(),
            estimation.Total, rates.Currency);
    }

    /// <summary>A pickup or return inspection made from the facade's readings, without a detailed checklist (not saved).</summary>
    internal async Task<Result<Inspection>> CreateQuickAsync(InspectionKind kind, Guid bookingId, VehicleCondition condition, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(new CreateInspectionRequest(kind, bookingId, null), cancellationToken);
        if (prepared.IsFailure) return prepared.Error;

        var inspection = creators.For(kind).CreateInspection(prepared.Value, clock.UtcNow);
        var read = inspection.RecordReadings(condition.Mileage, condition.FuelLevelPercent, condition.IsClean, condition.Notes ?? "Inspecție rapidă la ghișeu");
        if (read.IsFailure) return read.Error;

        repository.Add(inspection);
        return inspection;
    }

    private async Task<Result<InspectionRequest>> PrepareAsync(CreateInspectionRequest request, CancellationToken cancellationToken)
    {
        if (request.Kind == InspectionKind.Maintenance)
        {
            if (request.VehicleId is not { } maintenanceVehicleId) return InspectionErrors.VehicleRequired;
            var serviced = await fleet.GetVehicleAsync(maintenanceVehicleId, cancellationToken);
            if (serviced is null) return InspectionErrors.VehicleNotFound(maintenanceVehicleId);
            return new InspectionRequest(serviced.PartnerId, serviced.VehicleId, serviced.FuelType, null, null, currentUser.UserId, [], Reason: request.Reason);
        }

        if (request.BookingId is not { } bookingId) return InspectionErrors.BookingRequired(request.Kind);
        var booking = await bookings.GetBookingAsync(bookingId, cancellationToken);
        if (booking is null) return InspectionErrors.BookingNotFound(bookingId);

        if (await repository.GetForBookingAsync(bookingId, request.Kind, cancellationToken) is { } existing)
        {
            return InspectionErrors.AlreadyExists(request.Kind, existing.Id);
        }

        var vehicle = await fleet.GetVehicleAsync(booking.VehicleId, cancellationToken);
        if (vehicle is null) return InspectionErrors.VehicleNotFound(booking.VehicleId);

        PickupReference? pickup = null;
        if (request.Kind == InspectionKind.Return)
        {
            var pickupInspection = await repository.GetForBookingAsync(bookingId, InspectionKind.Pickup, cancellationToken);
            pickup = pickupInspection is { Status: not InspectionStatus.Draft, Mileage: { } km, FuelLevelPercent: { } fuel }
                ? new PickupReference(pickupInspection.Id, km, fuel)
                : booking.PickupMileage is { } bookedKm ? new PickupReference(null, bookedKm, booking.PickupFuelLevel ?? 100) : null;
        }

        return new InspectionRequest(booking.PartnerId, vehicle.VehicleId, vehicle.FuelType, booking.BookingId, booking.CustomerId, currentUser.UserId,
            booking.Extras.Select(e => e.Type).ToList(), pickup);
    }

    private async Task<IInspectionNode?> PickupTreeAsync(ReturnInspection inspection, CancellationToken cancellationToken) =>
        inspection.PickupInspectionId is { } pickupId && await repository.GetAsync(pickupId, cancellationToken) is { } pickup ? pickup.Tree() : null;

    private async Task<Result<Inspection>> ChangeAsync(Guid id, Func<Inspection, Result> change, CancellationToken cancellationToken)
    {
        var inspection = await repository.GetAsync(id, cancellationToken);
        if (inspection is null) return InspectionErrors.NotFound(id);

        var changed = change(inspection);
        if (changed.IsFailure) return changed.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : inspection;
    }

    private const string PhotoFolder = "inspections/photos";
}
