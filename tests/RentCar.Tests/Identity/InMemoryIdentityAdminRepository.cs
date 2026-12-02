using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Admin;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Results;

namespace RentCar.Tests.Identity;

internal sealed class InMemoryIdentityAdminRepository(InMemoryUserRepository users) : IIdentityAdminRepository
{
    public List<AdminAuditEntry> Audit { get; } = [];

    public List<PrivacyRequest> PrivacyRequests { get; } = [];

    public int Saves { get; private set; }

    public Task<(IReadOnlyList<User> Items, int TotalCount)> ListUsersAsync(UserListQuery query, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var all = users.Users.AsQueryable().Apply(query, utcNow)
            .Where(u => string.IsNullOrWhiteSpace(query.Text) || u.Email.Contains(query.Text, StringComparison.OrdinalIgnoreCase) ||
                        (u.FirstName + " " + u.LastName).Contains(query.Text, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return Task.FromResult<(IReadOnlyList<User>, int)>((all.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList(), all.Count));
    }

    public Task<IReadOnlyDictionary<Guid, string>> EmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(users.Users.Where(u => userIds.Contains(u.Id)).ToDictionary(u => u.Id, u => u.Email));

    public void Add(AdminAuditEntry entry) => Audit.Add(entry);

    public Task<(IReadOnlyList<AdminAuditEntry> Items, int TotalCount)> ListAuditAsync(AdminAuditQuery query, CancellationToken cancellationToken = default)
    {
        var all = Audit.AsQueryable().Apply(query).OrderByDescending(e => e.AtUtc).ToList();
        return Task.FromResult<(IReadOnlyList<AdminAuditEntry>, int)>((all.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList(), all.Count));
    }

    public void Add(PrivacyRequest request) => PrivacyRequests.Add(request);

    public Task<(IReadOnlyList<PrivacyRequest> Items, int TotalCount)> ListPrivacyRequestsAsync(PrivacyRequestQuery query, CancellationToken cancellationToken = default)
    {
        var all = PrivacyRequests.AsQueryable().Apply(query).OrderByDescending(r => r.AtUtc).ToList();
        return Task.FromResult<(IReadOnlyList<PrivacyRequest>, int)>((all.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList(), all.Count));
    }

    public Task<IReadOnlyList<ConsentCount>> CountLatestConsentsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ConsentCount>>(users.Users
            .SelectMany(u => u.Consents.GroupBy(c => c.Type).Select(g => g.OrderByDescending(c => c.RecordedAt).First()))
            .GroupBy(c => (c.Type, c.Version, c.Granted))
            .Select(g => new ConsentCount(g.Key.Type, g.Key.Version, g.Key.Granted, g.Count()))
            .ToList());

    public Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        Saves++;
        return Task.FromResult(Result.Success());
    }
}
