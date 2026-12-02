using FluentValidation;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Templates;
using RentCar.Modules.Contracts.Domain.Versioning;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Contracts.Application;

/// <summary>Contracts API. Controllers get it through <see cref="TenantContractServiceProxy"/>.</summary>
public interface IContractService
{
    Task<ContractOwner?> GetOwnerAsync(Guid contractId, CancellationToken cancellationToken = default);

    Task<ContractOwner?> GetOwnerForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<Result<ContractDto>> GetForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<Result<ContractDto>> GetAsync(Guid contractId, CancellationToken cancellationToken = default);

    Task<Result<OtpChallengeDto>> RequestOtpAsync(Guid contractId, RequestOtpRequest request, CancellationToken cancellationToken = default);

    Task<Result<ContractDto>> SignWithOtpAsync(Guid contractId, SignWithOtpRequest request, SignatureContext context, CancellationToken cancellationToken = default);

    Task<Result<ContractDto>> AddHandwrittenSignatureAsync(Guid contractId, HandwrittenSignatureRequest request, SignatureContext context, CancellationToken cancellationToken = default);

    Task<Result<ContractPdf>> GetPdfAsync(Guid contractId, CancellationToken cancellationToken = default);

    Task<Result<ContractSentDto>> SendByEmailAsync(Guid contractId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ContractVersionDto>>> ListVersionsAsync(Guid contractId, CancellationToken cancellationToken = default);

    Task<Result<ContractVersionDetailDto>> GetVersionAsync(Guid contractId, int version, CancellationToken cancellationToken = default);

    /// <summary>Differences from <paramref name="version"/> to <paramref name="toVersion"/> (default: the current version).</summary>
    Task<Result<ContractComparisonDto>> CompareAsync(Guid contractId, int version, int? toVersion, CancellationToken cancellationToken = default);

    Task<Result<ContractTemplateDto>> GetTemplateAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<ContractTemplateDto>> UpdateTemplateAsync(Guid partnerId, ContractTemplateRequest request, CancellationToken cancellationToken = default);
}

internal sealed class ContractService(
    IContractsRepository repository,
    ContractSigningService signing,
    ContractDocumentService documents,
    ContractTemplateProvider templates,
    IValidator<RequestOtpRequest> otpRequestValidator,
    IValidator<SignWithOtpRequest> signValidator,
    IValidator<HandwrittenSignatureRequest> handwrittenValidator,
    IValidator<ContractTemplateRequest> templateValidator,
    ICurrentUser currentUser) : IContractService
{
    public async Task<ContractOwner?> GetOwnerAsync(Guid contractId, CancellationToken cancellationToken = default) =>
        (await repository.GetAsync(contractId, cancellationToken))?.Owner();

    public async Task<ContractOwner?> GetOwnerForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        (await repository.GetLatestForBookingAsync(bookingId, cancellationToken))?.Owner();

    public async Task<Result<ContractDto>> GetForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
    {
        var contract = await repository.GetCurrentForBookingAsync(bookingId, cancellationToken)
                       ?? await repository.GetLatestForBookingAsync(bookingId, cancellationToken);
        return contract is null ? ContractErrors.NotFoundForBooking(bookingId) : contract.ToDto();
    }

    public async Task<Result<ContractDto>> GetAsync(Guid contractId, CancellationToken cancellationToken = default) =>
        await repository.GetAsync(contractId, cancellationToken) is { } contract ? contract.ToDto() : ContractErrors.NotFound(contractId);

    public async Task<Result<OtpChallengeDto>> RequestOtpAsync(Guid contractId, RequestOtpRequest request, CancellationToken cancellationToken = default) =>
        await otpRequestValidator.ValidateToErrorAsync(request, cancellationToken) is { } error
            ? error
            : await signing.RequestOtpAsync(contractId, request, cancellationToken);

    public async Task<Result<ContractDto>> SignWithOtpAsync(Guid contractId, SignWithOtpRequest request, SignatureContext context, CancellationToken cancellationToken = default) =>
        await signValidator.ValidateToErrorAsync(request, cancellationToken) is { } error
            ? error
            : await signing.SignWithOtpAsync(contractId, request, context, cancellationToken);

    public async Task<Result<ContractDto>> AddHandwrittenSignatureAsync(
        Guid contractId, HandwrittenSignatureRequest request, SignatureContext context, CancellationToken cancellationToken = default) =>
        await handwrittenValidator.ValidateToErrorAsync(request, cancellationToken) is { } error
            ? error
            : await signing.AddHandwrittenSignatureAsync(contractId, request, context, cancellationToken);

    public async Task<Result<ContractPdf>> GetPdfAsync(Guid contractId, CancellationToken cancellationToken = default) =>
        await repository.GetAsync(contractId, cancellationToken) is { } contract
            ? await documents.RenderAsync(contract, cancellationToken)
            : ContractErrors.NotFound(contractId);

    public async Task<Result<ContractSentDto>> SendByEmailAsync(Guid contractId, CancellationToken cancellationToken = default) =>
        await repository.GetAsync(contractId, cancellationToken) is { } contract
            ? await documents.SendByEmailAsync(contract, cancellationToken)
            : ContractErrors.NotFound(contractId);

    public async Task<Result<IReadOnlyList<ContractVersionDto>>> ListVersionsAsync(Guid contractId, CancellationToken cancellationToken = default)
    {
        var contract = await repository.GetAsync(contractId, cancellationToken);
        if (contract is null) return ContractErrors.NotFound(contractId);

        var history = await repository.GetHistoryAsync(contractId, cancellationToken);
        var versions = history.Versions.Select(m => m.ToVersionDto(m.Reason)).ToList();
        versions.Add(new ContractVersionDto(contract.CurrentVersion, IsCurrent: true, contract.ContentHash, null, null));
        return versions;
    }

    public async Task<Result<ContractVersionDetailDto>> GetVersionAsync(Guid contractId, int version, CancellationToken cancellationToken = default)
    {
        var contract = await repository.GetAsync(contractId, cancellationToken);
        if (contract is null) return ContractErrors.NotFound(contractId);

        var terms = await TermsOfAsync(contract, version, cancellationToken);
        return terms.IsFailure
            ? terms.Error
            : new ContractVersionDetailDto(version, version == contract.CurrentVersion, terms.Value.Hash, terms.Value.Terms);
    }

    public async Task<Result<ContractComparisonDto>> CompareAsync(Guid contractId, int version, int? toVersion, CancellationToken cancellationToken = default)
    {
        var contract = await repository.GetAsync(contractId, cancellationToken);
        if (contract is null) return ContractErrors.NotFound(contractId);

        var to = toVersion ?? contract.CurrentVersion;
        var before = await TermsOfAsync(contract, version, cancellationToken);
        if (before.IsFailure) return before.Error;
        var after = await TermsOfAsync(contract, to, cancellationToken);
        if (after.IsFailure) return after.Error;

        return new ContractComparisonDto(contract.Id, version, to, ContractComparer.Compare(before.Value.Terms, after.Value.Terms));
    }

    public async Task<Result<ContractTemplateDto>> GetTemplateAsync(Guid partnerId, CancellationToken cancellationToken = default)
    {
        var (template, isDefault) = await templates.GetAsync(partnerId, cancellationToken);
        return template.ToDto(isDefault);
    }

    public async Task<Result<ContractTemplateDto>> UpdateTemplateAsync(Guid partnerId, ContractTemplateRequest request, CancellationToken cancellationToken = default)
    {
        if (await templateValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;

        var template = await repository.GetTemplateAsync(partnerId, cancellationToken);
        if (template is null)
        {
            var created = ContractTemplate.Create(partnerId, request.Title, request.Body, request.CorporateClause, currentUser.UserId);
            if (created.IsFailure) return created.Error;
            template = created.Value;
            repository.Add(template);
        }
        else
        {
            var updated = template.Update(request.Title, request.Body, request.CorporateClause, currentUser.UserId);
            if (updated.IsFailure) return updated.Error;
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : template.ToDto(isDefault: false);
    }

    /// <summary>The current version comes from the contract; earlier ones from the caretaker.</summary>
    private async Task<Result<(ContractTerms Terms, string Hash)>> TermsOfAsync(RentalContract contract, int version, CancellationToken cancellationToken)
    {
        if (version == contract.CurrentVersion) return (contract.Terms, contract.ContentHash);

        var memento = (await repository.GetHistoryAsync(contract.Id, cancellationToken)).Get(version);
        return memento is null ? ContractErrors.VersionNotFound(version) : (memento.Terms, memento.ContentHash);
    }
}

/// <summary>
/// PROXY (spec §12, #9) — multi-tenant protection, as in the other modules. A client sees only its own contracts;
/// an operator only its company's (others → 404, existence not revealed); the admin everything. The terms template
/// is for the admin and the company's operators (client / mechanic → 403).
/// </summary>
internal sealed class TenantContractServiceProxy(IContractService inner, ICurrentUser currentUser) : IContractService
{
    public Task<ContractOwner?> GetOwnerAsync(Guid contractId, CancellationToken ct = default) => inner.GetOwnerAsync(contractId, ct);

    public Task<ContractOwner?> GetOwnerForBookingAsync(Guid bookingId, CancellationToken ct = default) => inner.GetOwnerForBookingAsync(bookingId, ct);

    public async Task<Result<ContractDto>> GetForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        Check(await inner.GetOwnerForBookingAsync(bookingId, ct), ContractErrors.NotFoundForBooking(bookingId)) is { } error
            ? error
            : await inner.GetForBookingAsync(bookingId, ct);

    public Task<Result<ContractDto>> GetAsync(Guid contractId, CancellationToken ct = default) =>
        GuardAsync(contractId, () => inner.GetAsync(contractId, ct), ct);

    public Task<Result<OtpChallengeDto>> RequestOtpAsync(Guid contractId, RequestOtpRequest request, CancellationToken ct = default) =>
        GuardAsync(contractId, () => inner.RequestOtpAsync(contractId, request, ct), ct);

    public Task<Result<ContractDto>> SignWithOtpAsync(Guid contractId, SignWithOtpRequest request, SignatureContext context, CancellationToken ct = default) =>
        GuardAsync(contractId, () => inner.SignWithOtpAsync(contractId, request, context, ct), ct);

    public Task<Result<ContractDto>> AddHandwrittenSignatureAsync(Guid contractId, HandwrittenSignatureRequest request, SignatureContext context, CancellationToken ct = default) =>
        GuardAsync(contractId, () => inner.AddHandwrittenSignatureAsync(contractId, request, context, ct), ct);

    public Task<Result<ContractPdf>> GetPdfAsync(Guid contractId, CancellationToken ct = default) =>
        GuardAsync(contractId, () => inner.GetPdfAsync(contractId, ct), ct);

    public Task<Result<ContractSentDto>> SendByEmailAsync(Guid contractId, CancellationToken ct = default) =>
        GuardAsync(contractId, () => inner.SendByEmailAsync(contractId, ct), ct);

    public Task<Result<IReadOnlyList<ContractVersionDto>>> ListVersionsAsync(Guid contractId, CancellationToken ct = default) =>
        GuardAsync(contractId, () => inner.ListVersionsAsync(contractId, ct), ct);

    public Task<Result<ContractVersionDetailDto>> GetVersionAsync(Guid contractId, int version, CancellationToken ct = default) =>
        GuardAsync(contractId, () => inner.GetVersionAsync(contractId, version, ct), ct);

    public Task<Result<ContractComparisonDto>> CompareAsync(Guid contractId, int version, int? toVersion, CancellationToken ct = default) =>
        GuardAsync(contractId, () => inner.CompareAsync(contractId, version, toVersion, ct), ct);

    public Task<Result<ContractTemplateDto>> GetTemplateAsync(Guid partnerId, CancellationToken ct = default) =>
        CheckTemplate(partnerId) is { } error ? Task.FromResult<Result<ContractTemplateDto>>(error) : inner.GetTemplateAsync(partnerId, ct);

    public Task<Result<ContractTemplateDto>> UpdateTemplateAsync(Guid partnerId, ContractTemplateRequest request, CancellationToken ct = default) =>
        CheckTemplate(partnerId) is { } error ? Task.FromResult<Result<ContractTemplateDto>>(error) : inner.UpdateTemplateAsync(partnerId, request, ct);

    private async Task<Result<T>> GuardAsync<T>(Guid contractId, Func<Task<Result<T>>> action, CancellationToken ct) =>
        Check(await inner.GetOwnerAsync(contractId, ct), ContractErrors.NotFound(contractId)) is { } error ? error : await action();

    private Error? Check(ContractOwner? owner, Error notFound)
    {
        if (!currentUser.IsInRole(UserRole.Client, UserRole.Operator, UserRole.Admin)) return ContractErrors.Forbidden;
        if (owner is null) return notFound;

        var visible = currentUser.Role == UserRole.Client
            ? owner.CustomerId == currentUser.UserId
            : currentUser.CanAccessPartner(owner.PartnerId);
        return visible ? null : notFound;
    }

    private Error? CheckTemplate(Guid partnerId)
    {
        if (!currentUser.IsInRole(UserRole.Operator, UserRole.Admin)) return ContractErrors.Forbidden;
        return currentUser.CanAccessPartner(partnerId) ? null : Error.NotFound("Contracts.PartnerNotFound", $"Partner '{partnerId}' was not found.");
    }
}

/// <summary>The real <see cref="IRentalContractService"/> for Booking (replaces the stub; not behind the proxy).</summary>
internal sealed class RentalContractService(IContractsRepository repository) : IRentalContractService
{
    public async Task<RentalContractSummary?> GetForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        (await repository.GetCurrentForBookingAsync(bookingId, cancellationToken))?.ToSummary();
}
