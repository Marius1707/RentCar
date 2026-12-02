using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RentCar.Modules.Identity.Domain.Admin;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Auth;
using RentCar.Shared.Contracts;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Identity.Application;

// ---- Queries and DTOs ----

/// <summary>Every user (staff and clients) for the Admin: by role, company, active / inactive, text (e-mail or name).</summary>
public sealed record UserListQuery
{
    public UserRole? Role { get; init; }

    public Guid? PartnerId { get; init; }

    public bool? IsActive { get; init; }

    /// <summary>Only the accounts locked now after too many failed sign-ins.</summary>
    public bool? LockedOut { get; init; }

    public string? Text { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 25;
}

public sealed record AdminReasonRequest(string Reason);

public sealed record AdminAuditQuery
{
    public Guid? ActorId { get; init; }

    /// <summary>Part of the action name or of the path (e.g. "Users", "partners").</summary>
    public string? Text { get; init; }

    public bool? Succeeded { get; init; }

    public DateTime? From { get; init; }

    public DateTime? To { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 50;
}

public sealed record AdminAuditEntryDto(Guid Id, Guid? ActorId, string? ActorEmail, string Action, string Method, string Path, int StatusCode, bool Succeeded,
    string? Details, string? CorrelationId, DateTime AtUtc);

public sealed record PrivacyRequestQuery
{
    public PrivacyRequestKind? Kind { get; init; }

    public PrivacyRequestStatus? Status { get; init; }

    public Guid? SubjectId { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 50;
}

/// <param name="SubjectLabel">The client's e-mail now ("șters" after an erasure: the record keeps only ids).</param>
public sealed record PrivacyRequestDto(Guid Id, Guid SubjectId, string? SubjectLabel, bool SubjectErased, PrivacyRequestKind Kind, PrivacyRequestStatus Status,
    bool ByAdmin, Guid? RequestedBy, string? Detail, DateTime AtUtc);

/// <summary>The current version of a consent text and how many users granted it (latest decision of each user).</summary>
public sealed record ConsentVersionDto(ConsentType Type, string CurrentVersion, bool Required, int GrantedCurrent, int GrantedOlder, int Withdrawn);

public sealed record ConsentOverviewDto(IReadOnlyList<ConsentVersionDto> Consents, int DocumentPhotoRetentionMonths);

public sealed record ConsentCount(ConsentType Type, string Version, bool Granted, int Users);

// ---- Persistence ----

public interface IIdentityAdminRepository
{
    Task<(IReadOnlyList<User> Items, int TotalCount)> ListUsersAsync(UserListQuery query, DateTime utcNow, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, string>> EmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default);

    void Add(AdminAuditEntry entry);

    Task<(IReadOnlyList<AdminAuditEntry> Items, int TotalCount)> ListAuditAsync(AdminAuditQuery query, CancellationToken cancellationToken = default);

    void Add(PrivacyRequest request);

    Task<(IReadOnlyList<PrivacyRequest> Items, int TotalCount)> ListPrivacyRequestsAsync(PrivacyRequestQuery query, CancellationToken cancellationToken = default);

    /// <summary>The latest consent decision of every user, counted by type, version and granted.</summary>
    Task<IReadOnlyList<ConsentCount>> CountLatestConsentsAsync(CancellationToken cancellationToken = default);

    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Filters shared by the EF repository and the in-memory one of the tests.</summary>
public static class IdentityAdminFilters
{
    public static IQueryable<User> Apply(this IQueryable<User> users, UserListQuery query, DateTime utcNow)
    {
        if (query.Role is { } role) users = users.Where(u => u.Role == role);
        if (query.PartnerId is { } partnerId) users = users.Where(u => u.PartnerId == partnerId);
        if (query.IsActive is { } active) users = users.Where(u => u.IsActive == active);
        if (query.LockedOut == true) users = users.Where(u => u.LockoutEndUtc != null && u.LockoutEndUtc > utcNow);
        return users;
    }

    public static IQueryable<AdminAuditEntry> Apply(this IQueryable<AdminAuditEntry> entries, AdminAuditQuery query)
    {
        if (query.ActorId is { } actor) entries = entries.Where(e => e.ActorId == actor);
        if (query.Succeeded is { } ok) entries = ok ? entries.Where(e => e.StatusCode >= 200 && e.StatusCode < 400) : entries.Where(e => e.StatusCode >= 400);
        if (query.From is { } from) entries = entries.Where(e => e.AtUtc >= from);
        if (query.To is { } to) entries = entries.Where(e => e.AtUtc < to);
        return entries;
    }

    public static IQueryable<PrivacyRequest> Apply(this IQueryable<PrivacyRequest> requests, PrivacyRequestQuery query)
    {
        if (query.Kind is { } kind) requests = requests.Where(r => r.Kind == kind);
        if (query.Status is { } status) requests = requests.Where(r => r.Status == status);
        if (query.SubjectId is { } subject) requests = requests.Where(r => r.SubjectId == subject);
        return requests;
    }
}

// ---- Service ----

/// <summary>The platform Admin's user management (deactivate, unlock, reset 2FA), audit journal, GDPR requests and consents.</summary>
public interface IIdentityAdminService
{
    Task<Result<PagedResult<UserDto>>> ListUsersAsync(UserListQuery query, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> DeactivateAsync(Guid userId, AdminReasonRequest request, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> ActivateAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> UnlockAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<Result<UserDto>> ResetTwoFactorAsync(Guid userId, AdminReasonRequest request, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<AdminAuditEntryDto>>> ListAuditAsync(AdminAuditQuery query, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<PrivacyRequestDto>>> ListPrivacyRequestsAsync(PrivacyRequestQuery query, CancellationToken cancellationToken = default);

    Task<Result<ConsentOverviewDto>> GetConsentsAsync(CancellationToken cancellationToken = default);
}

internal sealed class IdentityAdminService(
    IUserRepository users,
    IIdentityAdminRepository admin,
    ICurrentUser currentUser,
    IOptions<IdentityPrivacyOptions> privacy,
    TimeProvider timeProvider,
    IValidator<UserListQuery> listValidator,
    IValidator<AdminReasonRequest> reasonValidator) : IIdentityAdminService
{
    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<PagedResult<UserDto>>> ListUsersAsync(UserListQuery query, CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsAdmin()) return Forbidden;
        if (await listValidator.ValidateToErrorAsync(query, cancellationToken) is { } error) return error;
        var (items, total) = await admin.ListUsersAsync(query, UtcNow, cancellationToken);
        return new PagedResult<UserDto>(items.Select(u => u.ToDto()).ToList(), query.Page, query.PageSize, total);
    }

    public async Task<Result<UserDto>> DeactivateAsync(Guid userId, AdminReasonRequest request, CancellationToken cancellationToken = default) =>
        await reasonValidator.ValidateToErrorAsync(request, cancellationToken) ?? await ChangeAsync(userId, notYourself: true, u => u.Deactivate(UtcNow), cancellationToken);

    public Task<Result<UserDto>> ActivateAsync(Guid userId, CancellationToken cancellationToken = default) =>
        ChangeAsync(userId, notYourself: true, u => u.Activate(), cancellationToken);

    public Task<Result<UserDto>> UnlockAsync(Guid userId, CancellationToken cancellationToken = default) =>
        ChangeAsync(userId, notYourself: false, u =>
        {
            u.Unlock();
            return Result.Success();
        }, cancellationToken);

    public async Task<Result<UserDto>> ResetTwoFactorAsync(Guid userId, AdminReasonRequest request, CancellationToken cancellationToken = default) =>
        await reasonValidator.ValidateToErrorAsync(request, cancellationToken) ?? await ChangeAsync(userId, notYourself: true, u => u.ResetTwoFactor(UtcNow), cancellationToken);

    public async Task<Result<PagedResult<AdminAuditEntryDto>>> ListAuditAsync(AdminAuditQuery query, CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsAdmin()) return Forbidden;
        var (items, total) = await admin.ListAuditAsync(query with { PageSize = Math.Clamp(query.PageSize, 1, 200), Page = Math.Max(1, query.Page) }, cancellationToken);
        var emails = await admin.EmailsAsync(items.Where(e => e.ActorId is not null).Select(e => e.ActorId!.Value).Distinct().ToList(), cancellationToken);
        return new PagedResult<AdminAuditEntryDto>(items.Select(e => new AdminAuditEntryDto(e.Id, e.ActorId, e.ActorId is { } a ? emails.GetValueOrDefault(a) : null,
            e.Action, e.Method, e.Path, e.StatusCode, e.Succeeded, e.Details, e.CorrelationId, e.AtUtc)).ToList(), Math.Max(1, query.Page), Math.Clamp(query.PageSize, 1, 200), total);
    }

    public async Task<Result<PagedResult<PrivacyRequestDto>>> ListPrivacyRequestsAsync(PrivacyRequestQuery query, CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsAdmin()) return Forbidden;
        query = query with { PageSize = Math.Clamp(query.PageSize, 1, 200), Page = Math.Max(1, query.Page) };
        var (items, total) = await admin.ListPrivacyRequestsAsync(query, cancellationToken);
        var subjects = new Dictionary<Guid, User?>();
        foreach (var id in items.Select(r => r.SubjectId).Distinct()) subjects[id] = await users.GetByIdAsync(id, cancellationToken);
        return new PagedResult<PrivacyRequestDto>(items.Select(r =>
        {
            var subject = subjects[r.SubjectId];
            return new PrivacyRequestDto(r.Id, r.SubjectId, subject is { IsAnonymized: false } ? subject.Email : null, subject?.IsAnonymized ?? false, r.Kind, r.Status,
                r.ByAdmin, r.RequestedBy, r.Detail, r.AtUtc);
        }).ToList(), query.Page, query.PageSize, total);
    }

    public async Task<Result<ConsentOverviewDto>> GetConsentsAsync(CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsAdmin()) return Forbidden;
        var counts = await admin.CountLatestConsentsAsync(cancellationToken);
        var options = privacy.Value;
        ConsentVersionDto Row(ConsentType type, string version, bool required)
        {
            var ofType = counts.Where(c => c.Type == type).ToList();
            return new ConsentVersionDto(type, version, required,
                ofType.Where(c => c.Granted && c.Version == version).Sum(c => c.Users),
                ofType.Where(c => c.Granted && c.Version != version).Sum(c => c.Users),
                ofType.Where(c => !c.Granted).Sum(c => c.Users));
        }

        return new ConsentOverviewDto(
        [
            Row(ConsentType.Terms, options.TermsVersion, true),
            Row(ConsentType.DataProcessing, options.DataProcessingVersion, true),
            Row(ConsentType.Marketing, options.MarketingVersion, false)
        ], options.DocumentPhotoRetentionMonths);
    }

    private static Error Forbidden => Error.Forbidden("Identity.Forbidden", "Only a platform Admin can do this.");

    private async Task<Result<UserDto>> ChangeAsync(Guid userId, bool notYourself, Func<User, Result> change, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAdmin()) return Forbidden;
        if (notYourself && currentUser.UserId == userId) return AdminErrors.NotYourself;
        var user = await users.GetByIdAsync(userId, cancellationToken);
        if (user is null) return UserErrors.NotFound(userId);
        var changed = change(user);
        if (changed.IsFailure) return changed.Error;
        var saved = await users.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : user.ToDto();
    }
}

/// <summary>Writes the Admin's actions to the identity schema, in its own scope (the request's DbContexts are left alone).</summary>
internal sealed class AdminAuditLog(IServiceScopeFactory scopes) : IAdminAuditLog
{
    public async Task RecordAsync(AdminAuditRecord record, CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IIdentityAdminRepository>();
        repository.Add(AdminAuditEntry.Record(record.ActorId, record.Action, record.Method, record.Path, record.StatusCode, record.Details, record.CorrelationId, record.AtUtc));
        await repository.SaveChangesAsync(cancellationToken);
    }
}

internal sealed class UserListQueryValidator : AbstractValidator<UserListQuery>
{
    public UserListQueryValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Text).MaximumLength(100);
    }
}

internal sealed class AdminReasonRequestValidator : AbstractValidator<AdminReasonRequest>
{
    public AdminReasonRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}
