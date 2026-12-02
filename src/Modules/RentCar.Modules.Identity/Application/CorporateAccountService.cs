using FluentValidation;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Identity.Application;

public sealed record CorporateAccountRequest(
    string CompanyName,
    string Idno,
    string BillingEmail,
    string? BillingAddress,
    string FrameworkContractNumber,
    DateOnly ContractStart,
    DateOnly? ContractEnd,
    bool MonthlyBilling = true,
    bool IsActive = true);

public sealed record CorporateDriverRequest(Guid UserId);

public sealed record CorporateAccountDto(
    Guid Id,
    string CompanyName,
    string Idno,
    string BillingEmail,
    string? BillingAddress,
    string FrameworkContractNumber,
    DateOnly ContractStart,
    DateOnly? ContractEnd,
    bool MonthlyBilling,
    bool IsActive,
    IReadOnlyList<UserDto> Drivers);

public sealed class CorporateAccountRequestValidator : AbstractValidator<CorporateAccountRequest>
{
    public CorporateAccountRequestValidator()
    {
        RuleFor(x => x.CompanyName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Idno).NotEmpty().Matches("^[0-9]{13}$").WithMessage("IDNO must have exactly 13 digits.");
        RuleFor(x => x.BillingEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.BillingAddress).MaximumLength(300);
        RuleFor(x => x.FrameworkContractNumber).NotEmpty().MaximumLength(50);
        RuleFor(x => x.ContractEnd).GreaterThanOrEqualTo(x => x.ContractStart).When(x => x.ContractEnd.HasValue);
    }
}

/// <summary>Corporate (B2B) accounts and their drivers. Admin only.</summary>
public interface ICorporateAccountService
{
    Task<Result<IReadOnlyList<CorporateAccountDto>>> ListAsync(CancellationToken cancellationToken = default);

    Task<Result<CorporateAccountDto>> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Result<CorporateAccountDto>> CreateAsync(CorporateAccountRequest request, CancellationToken cancellationToken = default);

    Task<Result<CorporateAccountDto>> UpdateAsync(Guid id, CorporateAccountRequest request, CancellationToken cancellationToken = default);

    Task<Result<CorporateAccountDto>> AddDriverAsync(Guid id, CorporateDriverRequest request, CancellationToken cancellationToken = default);

    Task<Result<CorporateAccountDto>> RemoveDriverAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
}

internal sealed class CorporateAccountService(IUserRepository repository, IValidator<CorporateAccountRequest> validator) : ICorporateAccountService
{
    public async Task<Result<IReadOnlyList<CorporateAccountDto>>> ListAsync(CancellationToken cancellationToken = default)
    {
        var accounts = await repository.ListCorporateAccountsAsync(cancellationToken);
        var result = new List<CorporateAccountDto>();
        foreach (var account in accounts)
        {
            result.Add(await ToDtoAsync(account, cancellationToken));
        }

        return Result.Success<IReadOnlyList<CorporateAccountDto>>(result);
    }

    public async Task<Result<CorporateAccountDto>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var account = await repository.GetCorporateAccountAsync(id, cancellationToken);
        return account is null ? NotFound(id) : await ToDtoAsync(account, cancellationToken);
    }

    public async Task<Result<CorporateAccountDto>> CreateAsync(CorporateAccountRequest r, CancellationToken cancellationToken = default)
    {
        if (await validator.ValidateToErrorAsync(r, cancellationToken) is { } error) return error;
        if (await repository.CorporateIdnoExistsAsync(r.Idno.Trim(), cancellationToken))
        {
            return Error.Conflict("Identity.Corporate.DuplicateIdno", $"A corporate account with IDNO '{r.Idno}' already exists.");
        }

        var account = CorporateAccount.Create(r.CompanyName, r.Idno, r.BillingEmail, r.BillingAddress, r.FrameworkContractNumber, r.ContractStart, r.ContractEnd, r.MonthlyBilling);
        repository.AddCorporateAccount(account);
        return await SaveAsync(account, cancellationToken);
    }

    public async Task<Result<CorporateAccountDto>> UpdateAsync(Guid id, CorporateAccountRequest r, CancellationToken cancellationToken = default)
    {
        if (await validator.ValidateToErrorAsync(r, cancellationToken) is { } error) return error;

        var account = await repository.GetCorporateAccountAsync(id, cancellationToken);
        if (account is null) return NotFound(id);

        account.Update(r.CompanyName, r.BillingEmail, r.BillingAddress, r.FrameworkContractNumber, r.ContractStart, r.ContractEnd, r.MonthlyBilling, r.IsActive);
        return await SaveAsync(account, cancellationToken);
    }

    public Task<Result<CorporateAccountDto>> AddDriverAsync(Guid id, CorporateDriverRequest request, CancellationToken cancellationToken = default) =>
        LinkAsync(id, request.UserId, link: true, cancellationToken);

    public Task<Result<CorporateAccountDto>> RemoveDriverAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
        LinkAsync(id, userId, link: false, cancellationToken);

    private async Task<Result<CorporateAccountDto>> LinkAsync(Guid id, Guid userId, bool link, CancellationToken cancellationToken)
    {
        var account = await repository.GetCorporateAccountAsync(id, cancellationToken);
        if (account is null) return NotFound(id);

        var user = await repository.GetByIdAsync(userId, cancellationToken);
        if (user is null) return UserErrors.NotFound(userId);
        if (!link && user.ClientProfile?.CorporateAccountId != id) return UserErrors.NotFound(userId);

        var changed = user.SetCorporateAccount(link ? id : null);
        return changed.IsFailure ? changed.Error : await SaveAsync(account, cancellationToken);
    }

    private async Task<Result<CorporateAccountDto>> SaveAsync(CorporateAccount account, CancellationToken cancellationToken)
    {
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : await ToDtoAsync(account, cancellationToken);
    }

    private async Task<CorporateAccountDto> ToDtoAsync(CorporateAccount a, CancellationToken cancellationToken)
    {
        var drivers = await repository.ListCorporateDriversAsync(a.Id, cancellationToken);
        return new CorporateAccountDto(a.Id, a.CompanyName, a.Idno, a.BillingEmail, a.BillingAddress, a.FrameworkContractNumber,
            a.ContractStart, a.ContractEnd, a.MonthlyBilling, a.IsActive, drivers.Select(d => d.ToDto()).ToList());
    }

    private static Error NotFound(Guid id) => Error.NotFound("Identity.Corporate.NotFound", $"Corporate account '{id}' was not found.");
}
