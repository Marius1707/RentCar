using FluentValidation;
using Microsoft.AspNetCore.Identity;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Auth;
using RentCar.Shared.Contracts;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Identity.Application;

public interface IUserService
{
    Task<Result<UserDto>> GetCurrentAsync(CancellationToken cancellationToken = default);

    Task<Result<UserDto>> UpdateMyProfileAsync(UpdateClientProfileRequest request, CancellationToken cancellationToken = default);

    /// <summary>Language of the user's notifications (ro, ru, en).</summary>
    Task<Result<UserDto>> SetMyLanguageAsync(string language, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> GetAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> CreateStaffAsync(CreateStaffUserRequest request, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<UserDto>>> ListClientsAsync(ClientListQuery query, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> ApproveDocumentsAsync(Guid clientId, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> RejectDocumentsAsync(Guid clientId, RejectDocumentsRequest request, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> BlacklistAsync(Guid clientId, BlacklistClientRequest request, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> RemoveFromBlacklistAsync(Guid clientId, CancellationToken cancellationToken = default);
}

internal sealed class UserService(
    IUserRepository users,
    ICurrentUser currentUser,
    IPartnerDirectory partnerDirectory,
    IPasswordHasher<User> passwordHasher,
    TimeProvider timeProvider,
    IValidator<UpdateClientProfileRequest> profileValidator,
    IValidator<CreateStaffUserRequest> staffValidator,
    IValidator<ClientListQuery> listValidator,
    IValidator<RejectDocumentsRequest> rejectValidator,
    IValidator<BlacklistClientRequest> blacklistValidator) : IUserService
{
    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<UserDto>> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return UserErrors.Unauthenticated;
        }

        return await GetAsync(userId, cancellationToken);
    }

    public async Task<Result<UserDto>> SetMyLanguageAsync(string language, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId) return UserErrors.Unauthenticated;

        var user = await users.GetByIdAsync(userId, cancellationToken);
        if (user is null) return UserErrors.NotFound(userId);

        var changed = user.SetPreferredLanguage(language ?? string.Empty);
        return changed.IsFailure ? changed.Error : await SaveAndMap(user, cancellationToken);
    }

    public async Task<Result<UserDto>> UpdateMyProfileAsync(UpdateClientProfileRequest request, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return UserErrors.Unauthenticated;
        }

        if (await profileValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        var user = await users.GetByIdAsync(userId, cancellationToken);
        if (user is null)
        {
            return UserErrors.NotFound(userId);
        }

        if (await users.IdnpExistsAsync(request.Idnp.Trim(), userId, cancellationToken))
        {
            return UserErrors.DuplicateIdnp;
        }

        var updated = user.UpdateClientProfile(request.FirstName, request.LastName, request.ToDetails());
        return updated.IsFailure ? updated.Error : await SaveAndMap(user, cancellationToken);
    }

    public async Task<Result<UserDto>> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await users.GetByIdAsync(userId, cancellationToken);
        return user is null ? UserErrors.NotFound(userId) : user.ToDto();
    }

    public async Task<Result<UserDto>> CreateStaffAsync(CreateStaffUserRequest request, CancellationToken cancellationToken = default)
    {
        if (await staffValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        var email = User.NormalizeEmail(request.Email);
        if (await users.EmailExistsAsync(email, cancellationToken))
        {
            return UserErrors.DuplicateEmail(email);
        }

        if (request.PartnerId is { } partnerId && !await partnerDirectory.PartnerExistsAsync(partnerId, cancellationToken))
        {
            return UserErrors.UnknownPartner(partnerId);
        }

        var created = User.CreateStaff(email, request.FirstName, request.LastName, request.Role, request.PartnerId, UtcNow);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var user = created.Value;
        user.SetPasswordHash(passwordHasher.HashPassword(user, request.Password));
        users.Add(user);

        return await SaveAndMap(user, cancellationToken);
    }

    public async Task<Result<PagedResult<UserDto>>> ListClientsAsync(ClientListQuery query, CancellationToken cancellationToken = default)
    {
        if (await listValidator.ValidateToErrorAsync(query, cancellationToken) is { } error)
        {
            return error;
        }

        var (items, total) = await users.ListClientsAsync(query, cancellationToken);
        return new PagedResult<UserDto>(items.Select(u => u.ToDto()).ToList(), query.Page, query.PageSize, total);
    }

    public Task<Result<UserDto>> ApproveDocumentsAsync(Guid clientId, CancellationToken cancellationToken = default) =>
        ModifyClientAsync(clientId, (user, actorId) => user.ApproveDocuments(actorId, UtcNow), cancellationToken);

    public async Task<Result<UserDto>> RejectDocumentsAsync(Guid clientId, RejectDocumentsRequest request, CancellationToken cancellationToken = default)
    {
        if (await rejectValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        return await ModifyClientAsync(clientId, (user, actorId) => user.RejectDocuments(actorId, request.Reason, UtcNow), cancellationToken);
    }

    public async Task<Result<UserDto>> BlacklistAsync(Guid clientId, BlacklistClientRequest request, CancellationToken cancellationToken = default)
    {
        if (await blacklistValidator.ValidateToErrorAsync(request, cancellationToken) is { } error)
        {
            return error;
        }

        return await ModifyClientAsync(clientId, (user, actorId) => user.Blacklist(actorId, request.Reason, UtcNow), cancellationToken);
    }

    public Task<Result<UserDto>> RemoveFromBlacklistAsync(Guid clientId, CancellationToken cancellationToken = default) =>
        ModifyClientAsync(clientId, (user, _) => user.RemoveFromBlacklist(UtcNow), cancellationToken);

    private async Task<Result<UserDto>> ModifyClientAsync(Guid clientId, Func<User, Guid, Result> change, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return UserErrors.Unauthenticated;
        }

        var user = await users.GetByIdAsync(clientId, cancellationToken);
        if (user is null)
        {
            return UserErrors.NotFound(clientId);
        }

        var changed = change(user, actorId);
        return changed.IsFailure ? changed.Error : await SaveAndMap(user, cancellationToken);
    }

    private async Task<Result<UserDto>> SaveAndMap(User user, CancellationToken cancellationToken)
    {
        var saved = await users.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : user.ToDto();
    }
}
