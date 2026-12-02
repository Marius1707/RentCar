using FluentValidation;
using RentCar.Modules.Inspections.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Inspections.Application;

/// <summary>Inspections API. Controllers get it through <see cref="TenantInspectionApiProxy"/>.</summary>
public interface IInspectionApi
{
    Task<InspectionOwner?> GetOwnerAsync(Guid inspectionId, CancellationToken cancellationToken = default);

    Task<Guid?> GetPartnerForNewAsync(CreateInspectionRequest request, CancellationToken cancellationToken = default);

    Task<Guid?> GetCasePartnerAsync(Guid caseId, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> CreateAsync(CreateInspectionRequest request, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<InspectionDto>>> ListAsync(InspectionFilter filter, CancellationToken cancellationToken = default);

    Task<Result<TreeNodeDto>> GetTreeAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> RecordReadingsAsync(Guid id, ReadingsRequest request, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> AnswerChecklistAsync(Guid id, ChecklistRequest request, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> AddDamageAsync(Guid id, AddDamageRequest request, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> RemoveDamageAsync(Guid id, Guid damageId, CancellationToken cancellationToken = default);

    /// <summary>A damage found after the booking was closed: its own case, invoiced separately once approved.</summary>
    Task<Result<DamageCaseDto>> ReportLateDamageAsync(Guid id, AddDamageRequest request, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> AddPhotoAsync(Guid id, Guid damageId, PhotoRequest request, CancellationToken cancellationToken = default);

    Task<Result<InspectionPhoto>> GetPhotoAsync(Guid id, Guid damageId, int index, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> CompleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Result<NewDamagesDto>> GetNewDamagesAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Result<DocumentOtpSent>> RequestConfirmationOtpAsync(Guid id, ConfirmationOtpRequest request, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> ConfirmWithOtpAsync(Guid id, ConfirmWithOtpRequest request, string? ipAddress, string? userAgent, CancellationToken cancellationToken = default);

    Task<Result<InspectionDto>> ConfirmHandwrittenAsync(Guid id, ConfirmHandwrittenRequest request, string? ipAddress, string? userAgent, CancellationToken cancellationToken = default);

    Task<Result<InspectionPdf>> GetPdfAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<DamageCaseDto>>> ListCasesAsync(DamageCaseFilter filter, CancellationToken cancellationToken = default);

    Task<Result<DamageCaseDto>> GetCaseAsync(Guid caseId, CancellationToken cancellationToken = default);

    Task<Result<DamageCaseDto>> EstimateCaseAsync(Guid caseId, EstimateRequest request, CancellationToken cancellationToken = default);

    Task<Result<DamageCaseDto>> ApproveCaseAsync(Guid caseId, ApproveRequest request, CancellationToken cancellationToken = default);

    Task<Result<DamageCaseDto>> WaiveCaseAsync(Guid caseId, WaiveRequest request, CancellationToken cancellationToken = default);

    Task<Result<DamageRateCardDto>> GetRateCardAsync(Guid partnerId, CancellationToken cancellationToken = default);

    /// <summary>The inspections of a local day (default today): pickups, returns (with the overdue ones) and open quality checks.</summary>
    Task<Result<InspectionAgendaDto>> GetAgendaAsync(Guid? partnerId, DateOnly? date, CancellationToken cancellationToken = default);

    Task<Result<DamageRateCardDto>> UpdateRateCardAsync(Guid partnerId, DamageRateCardRequest request, CancellationToken cancellationToken = default);
}

internal sealed class InspectionApi(
    IInspectionsRepository repository,
    InspectionWorkflow workflow,
    DamageCaseService cases,
    InspectionConfirmationService confirmations,
    InspectionReportService reports,
    DamageRateCardProvider rateCards,
    InspectionAgendaService agenda,
    IServiceProvider validators) : IInspectionApi
{
    public async Task<Result<InspectionAgendaDto>> GetAgendaAsync(Guid? partnerId, DateOnly? date, CancellationToken ct = default) =>
        await agenda.GetAsync(partnerId, date, ct);

    public async Task<InspectionOwner?> GetOwnerAsync(Guid inspectionId, CancellationToken ct = default) => (await repository.GetAsync(inspectionId, ct))?.Owner();

    public Task<Guid?> GetPartnerForNewAsync(CreateInspectionRequest request, CancellationToken ct = default) => workflow.PartnerOfAsync(request, ct);

    public async Task<Guid?> GetCasePartnerAsync(Guid caseId, CancellationToken ct = default) => (await repository.GetCaseAsync(caseId, ct))?.PartnerId;

    public async Task<Result<InspectionDto>> CreateAsync(CreateInspectionRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Dto(await workflow.CreateAsync(request, ct));

    public async Task<Result<InspectionDto>> GetAsync(Guid id, CancellationToken ct = default) =>
        await repository.GetAsync(id, ct) is { } inspection ? inspection.ToDto() : InspectionErrors.NotFound(id);

    public async Task<Result<IReadOnlyList<InspectionDto>>> ListAsync(InspectionFilter filter, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<InspectionDto>>((await repository.ListAsync(filter, ct)).Select(i => i.ToDto()).ToList());

    public async Task<Result<TreeNodeDto>> GetTreeAsync(Guid id, CancellationToken ct = default) =>
        await repository.GetAsync(id, ct) is { } inspection ? inspection.Tree().ToDto() : InspectionErrors.NotFound(id);

    public async Task<Result<InspectionDto>> RecordReadingsAsync(Guid id, ReadingsRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Dto(await workflow.RecordReadingsAsync(id, request, ct));

    public async Task<Result<InspectionDto>> AnswerChecklistAsync(Guid id, ChecklistRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Dto(await workflow.AnswerChecklistAsync(id, request, ct));

    public async Task<Result<InspectionDto>> AddDamageAsync(Guid id, AddDamageRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Dto(await workflow.AddDamageAsync(id, request, ct));

    public async Task<Result<InspectionDto>> RemoveDamageAsync(Guid id, Guid damageId, CancellationToken ct = default) =>
        Dto(await workflow.RemoveDamageAsync(id, damageId, ct));

    public async Task<Result<InspectionDto>> AddPhotoAsync(Guid id, Guid damageId, PhotoRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Dto(await workflow.AddPhotoAsync(id, damageId, request, ct));

    public async Task<Result<DamageCaseDto>> ReportLateDamageAsync(Guid id, AddDamageRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? CaseDto(await workflow.ReportLateDamageAsync(id, request, ct));

    public Task<Result<InspectionPhoto>> GetPhotoAsync(Guid id, Guid damageId, int index, CancellationToken ct = default) =>
        workflow.GetPhotoAsync(id, damageId, index, ct);

    public async Task<Result<InspectionDto>> CompleteAsync(Guid id, CancellationToken ct = default) => Dto(await workflow.CompleteAsync(id, ct));

    public Task<Result<NewDamagesDto>> GetNewDamagesAsync(Guid id, CancellationToken ct = default) => workflow.GetNewDamagesAsync(id, ct);

    public async Task<Result<DocumentOtpSent>> RequestConfirmationOtpAsync(Guid id, ConfirmationOtpRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) is { } error ? error : await confirmations.RequestOtpAsync(id, request, ct);

    public async Task<Result<InspectionDto>> ConfirmWithOtpAsync(Guid id, ConfirmWithOtpRequest request, string? ipAddress, string? userAgent, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Dto(await confirmations.ConfirmWithOtpAsync(id, request, confirmations.Origin(ipAddress, userAgent), ct));

    public async Task<Result<InspectionDto>> ConfirmHandwrittenAsync(Guid id, ConfirmHandwrittenRequest request, string? ipAddress, string? userAgent, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? Dto(await confirmations.ConfirmHandwrittenAsync(id, request, confirmations.Origin(ipAddress, userAgent), ct));

    public Task<Result<InspectionPdf>> GetPdfAsync(Guid id, CancellationToken ct = default) => reports.RenderAsync(id, ct);

    public async Task<Result<IReadOnlyList<DamageCaseDto>>> ListCasesAsync(DamageCaseFilter filter, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<DamageCaseDto>>((await repository.ListCasesAsync(filter, ct)).Select(c => c.ToDto()).ToList());

    public async Task<Result<DamageCaseDto>> GetCaseAsync(Guid caseId, CancellationToken ct = default) =>
        await repository.GetCaseAsync(caseId, ct) is { } damageCase ? damageCase.ToDto() : InspectionErrors.CaseNotFound(caseId);

    public async Task<Result<DamageCaseDto>> EstimateCaseAsync(Guid caseId, EstimateRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? CaseDto(await cases.EstimateAsync(caseId, request, ct));

    public async Task<Result<DamageCaseDto>> ApproveCaseAsync(Guid caseId, ApproveRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? CaseDto(await cases.ApproveAsync(caseId, request, ct));

    public async Task<Result<DamageCaseDto>> WaiveCaseAsync(Guid caseId, WaiveRequest request, CancellationToken ct = default) =>
        await ValidateAsync(request, ct) ?? CaseDto(await cases.WaiveAsync(caseId, request, ct));

    public async Task<Result<DamageRateCardDto>> GetRateCardAsync(Guid partnerId, CancellationToken ct = default)
    {
        var (card, isDefault) = await rateCards.GetAsync(partnerId, ct);
        return card.ToDto(isDefault);
    }

    public async Task<Result<DamageRateCardDto>> UpdateRateCardAsync(Guid partnerId, DamageRateCardRequest request, CancellationToken ct = default)
    {
        var card = await repository.GetRateCardAsync(partnerId, ct);
        var isNew = card is null;
        card ??= DamageRateCard.CreateDefault(partnerId);

        var updated = card.Update(request.Currency, request.BaseCosts, request.ComponentFactors, request.SeverityFactors);
        if (updated.IsFailure) return updated.Error;
        if (isNew) repository.Add(card);

        var saved = await repository.SaveChangesAsync(ct);
        return saved.IsFailure ? saved.Error : card.ToDto(isDefault: false);
    }

    private async Task<Error?> ValidateAsync<T>(T request, CancellationToken ct) =>
        validators.GetService(typeof(IValidator<T>)) is IValidator<T> validator ? await validator.ValidateToErrorAsync(request, ct) : null;

    private static Result<InspectionDto> Dto(Result<Inspection> result) => result.IsSuccess ? result.Value.ToDto() : result.Error;

    private static Result<DamageCaseDto> CaseDto(Result<DamageCase> result) => result.IsSuccess ? result.Value.ToDto() : result.Error;
}

/// <summary>
/// PROXY (spec §12, #9) — multi-tenant protection, as in the other modules. Staff (operator, mechanic) only see their
/// company's inspections and damage cases (others → 404); a client only its own inspections, read and confirm.
/// Mechanics estimate damage cases, operators approve / waive them; the rate card is for operators and the admin.
/// </summary>
internal sealed class TenantInspectionApiProxy(IInspectionApi inner, ICurrentUser user) : IInspectionApi
{
    private static readonly UserRole[] Staff = [UserRole.Admin, UserRole.Operator, UserRole.Mechanic];
    private static readonly UserRole[] Readers = [UserRole.Admin, UserRole.Operator, UserRole.Mechanic, UserRole.Client];

    public Task<InspectionOwner?> GetOwnerAsync(Guid id, CancellationToken ct = default) => inner.GetOwnerAsync(id, ct);

    public Task<Guid?> GetPartnerForNewAsync(CreateInspectionRequest request, CancellationToken ct = default) => inner.GetPartnerForNewAsync(request, ct);

    public Task<Guid?> GetCasePartnerAsync(Guid caseId, CancellationToken ct = default) => inner.GetCasePartnerAsync(caseId, ct);

    public async Task<Result<InspectionDto>> CreateAsync(CreateInspectionRequest request, CancellationToken ct = default)
    {
        if (!user.IsInRole(Staff)) return InspectionErrors.Forbidden;
        var partnerId = await inner.GetPartnerForNewAsync(request, ct);
        // Unknown booking / vehicle: let the service report it; another company's: not revealed.
        if (partnerId is { } id && !user.CanAccessPartner(id))
            return request.BookingId is { } b ? InspectionErrors.BookingNotFound(b) : InspectionErrors.VehicleNotFound(request.VehicleId ?? Guid.Empty);
        return await inner.CreateAsync(request, ct);
    }

    public Task<Result<InspectionDto>> GetAsync(Guid id, CancellationToken ct = default) => Read(id, () => inner.GetAsync(id, ct), ct);

    public Task<Result<IReadOnlyList<InspectionDto>>> ListAsync(InspectionFilter filter, CancellationToken ct = default) =>
        user.Role == UserRole.Client && user.UserId is { } clientId
            ? inner.ListAsync(filter with { PartnerId = null, CustomerId = clientId }, ct) // a client lists only the reports of its own rentals
        : Scope(filter.PartnerId) is var (ok, partnerId) && ok
            ? inner.ListAsync(filter with { PartnerId = partnerId }, ct)
            : Task.FromResult<Result<IReadOnlyList<InspectionDto>>>(InspectionErrors.Forbidden);

    public Task<Result<TreeNodeDto>> GetTreeAsync(Guid id, CancellationToken ct = default) => Read(id, () => inner.GetTreeAsync(id, ct), ct);

    public Task<Result<InspectionDto>> RecordReadingsAsync(Guid id, ReadingsRequest request, CancellationToken ct = default) =>
        Write(id, () => inner.RecordReadingsAsync(id, request, ct), ct);

    public Task<Result<InspectionDto>> AnswerChecklistAsync(Guid id, ChecklistRequest request, CancellationToken ct = default) =>
        Write(id, () => inner.AnswerChecklistAsync(id, request, ct), ct);

    public Task<Result<InspectionDto>> AddDamageAsync(Guid id, AddDamageRequest request, CancellationToken ct = default) =>
        Write(id, () => inner.AddDamageAsync(id, request, ct), ct);

    public Task<Result<InspectionDto>> RemoveDamageAsync(Guid id, Guid damageId, CancellationToken ct = default) =>
        Write(id, () => inner.RemoveDamageAsync(id, damageId, ct), ct);

    public Task<Result<InspectionDto>> AddPhotoAsync(Guid id, Guid damageId, PhotoRequest request, CancellationToken ct = default) =>
        Write(id, () => inner.AddPhotoAsync(id, damageId, request, ct), ct);

    public Task<Result<DamageCaseDto>> ReportLateDamageAsync(Guid id, AddDamageRequest request, CancellationToken ct = default) =>
        Write(id, () => inner.ReportLateDamageAsync(id, request, ct), ct);

    public Task<Result<InspectionPhoto>> GetPhotoAsync(Guid id, Guid damageId, int index, CancellationToken ct = default) =>
        Read(id, () => inner.GetPhotoAsync(id, damageId, index, ct), ct);

    public Task<Result<InspectionDto>> CompleteAsync(Guid id, CancellationToken ct = default) => Write(id, () => inner.CompleteAsync(id, ct), ct);

    public Task<Result<NewDamagesDto>> GetNewDamagesAsync(Guid id, CancellationToken ct = default) => Read(id, () => inner.GetNewDamagesAsync(id, ct), ct);

    public Task<Result<DocumentOtpSent>> RequestConfirmationOtpAsync(Guid id, ConfirmationOtpRequest request, CancellationToken ct = default) =>
        Read(id, () => inner.RequestConfirmationOtpAsync(id, request, ct), ct, staffRoles: [UserRole.Admin, UserRole.Operator]);

    public Task<Result<InspectionDto>> ConfirmWithOtpAsync(Guid id, ConfirmWithOtpRequest request, string? ip, string? userAgent, CancellationToken ct = default) =>
        Read(id, () => inner.ConfirmWithOtpAsync(id, request, ip, userAgent, ct), ct, staffRoles: [UserRole.Admin, UserRole.Operator]);

    public Task<Result<InspectionDto>> ConfirmHandwrittenAsync(Guid id, ConfirmHandwrittenRequest request, string? ip, string? userAgent, CancellationToken ct = default) =>
        Read(id, () => inner.ConfirmHandwrittenAsync(id, request, ip, userAgent, ct), ct, staffRoles: [UserRole.Admin, UserRole.Operator]);

    public Task<Result<InspectionPdf>> GetPdfAsync(Guid id, CancellationToken ct = default) => Read(id, () => inner.GetPdfAsync(id, ct), ct);

    public Task<Result<IReadOnlyList<DamageCaseDto>>> ListCasesAsync(DamageCaseFilter filter, CancellationToken ct = default) =>
        Scope(filter.PartnerId) is var (ok, partnerId) && ok
            ? inner.ListCasesAsync(filter with { PartnerId = partnerId }, ct)
            : Task.FromResult<Result<IReadOnlyList<DamageCaseDto>>>(InspectionErrors.Forbidden);

    public Task<Result<DamageCaseDto>> GetCaseAsync(Guid caseId, CancellationToken ct = default) => Case(caseId, Staff, () => inner.GetCaseAsync(caseId, ct), ct);

    public Task<Result<DamageCaseDto>> EstimateCaseAsync(Guid caseId, EstimateRequest request, CancellationToken ct = default) =>
        Case(caseId, [UserRole.Admin, UserRole.Mechanic], () => inner.EstimateCaseAsync(caseId, request, ct), ct);

    public Task<Result<DamageCaseDto>> ApproveCaseAsync(Guid caseId, ApproveRequest request, CancellationToken ct = default) =>
        Case(caseId, [UserRole.Admin, UserRole.Operator], () => inner.ApproveCaseAsync(caseId, request, ct), ct);

    public Task<Result<DamageCaseDto>> WaiveCaseAsync(Guid caseId, WaiveRequest request, CancellationToken ct = default) =>
        Case(caseId, [UserRole.Admin, UserRole.Operator], () => inner.WaiveCaseAsync(caseId, request, ct), ct);

    public Task<Result<InspectionAgendaDto>> GetAgendaAsync(Guid? partnerId, DateOnly? date, CancellationToken ct = default) =>
        user.IsInRole(Staff) && Scope(partnerId) is var (ok, scoped) && ok
            ? inner.GetAgendaAsync(scoped, date, ct)
            : Task.FromResult<Result<InspectionAgendaDto>>(InspectionErrors.Forbidden);

    public Task<Result<DamageRateCardDto>> GetRateCardAsync(Guid partnerId, CancellationToken ct = default) =>
        RateCardAllowed(partnerId) is { } error ? Task.FromResult<Result<DamageRateCardDto>>(error) : inner.GetRateCardAsync(partnerId, ct);

    public Task<Result<DamageRateCardDto>> UpdateRateCardAsync(Guid partnerId, DamageRateCardRequest request, CancellationToken ct = default) =>
        RateCardAllowed(partnerId) is { } error ? Task.FromResult<Result<DamageRateCardDto>>(error) : inner.UpdateRateCardAsync(partnerId, request, ct);

    /// <summary>Clients: their own inspections; staff (default: all staff roles): their company's.</summary>
    private async Task<Result<T>> Read<T>(Guid id, Func<Task<Result<T>>> action, CancellationToken ct, UserRole[]? staffRoles = null)
    {
        if (!user.IsInRole(Readers)) return InspectionErrors.Forbidden;
        var owner = await inner.GetOwnerAsync(id, ct);
        if (owner is null) return InspectionErrors.NotFound(id);

        if (user.Role == UserRole.Client)
        {
            return owner.CustomerId == user.UserId ? await action() : InspectionErrors.NotFound(id);
        }

        if (!user.CanAccessPartner(owner.PartnerId)) return InspectionErrors.NotFound(id);
        return user.IsInRole(staffRoles ?? Staff) ? await action() : InspectionErrors.Forbidden;
    }

    private async Task<Result<T>> Write<T>(Guid id, Func<Task<Result<T>>> action, CancellationToken ct)
    {
        if (!user.IsInRole(Staff)) return InspectionErrors.Forbidden;
        var owner = await inner.GetOwnerAsync(id, ct);
        return owner is null || !user.CanAccessPartner(owner.PartnerId) ? InspectionErrors.NotFound(id) : await action();
    }

    private async Task<Result<T>> Case<T>(Guid caseId, UserRole[] roles, Func<Task<Result<T>>> action, CancellationToken ct)
    {
        if (!user.IsInRole(Staff)) return InspectionErrors.Forbidden;
        var partnerId = await inner.GetCasePartnerAsync(caseId, ct);
        if (partnerId is null || !user.CanAccessPartner(partnerId.Value)) return InspectionErrors.CaseNotFound(caseId);
        return user.IsInRole(roles) ? await action() : InspectionErrors.Forbidden;
    }

    /// <summary>Admin keeps its filter; operators and mechanics always see their own company.</summary>
    private (bool Allowed, Guid? PartnerId) Scope(Guid? requested) =>
        user.IsAdmin() ? (true, requested)
        : user.IsInRole(UserRole.Operator, UserRole.Mechanic) && user.PartnerId is { } own ? (true, own)
        : (false, null);

    private Error? RateCardAllowed(Guid partnerId) =>
        !user.IsInRole(UserRole.Admin, UserRole.Operator) ? InspectionErrors.Forbidden
        : user.CanAccessPartner(partnerId) ? null
        : Error.NotFound("Inspections.PartnerNotFound", $"Partner '{partnerId}' was not found.");
}
