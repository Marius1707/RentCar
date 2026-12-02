using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Admin;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Results;

namespace RentCar.Modules.Identity.Infrastructure.Persistence;

internal sealed class IdentityAdminRepository(IdentityDbContext dbContext) : IIdentityAdminRepository
{
    public async Task<(IReadOnlyList<User> Items, int TotalCount)> ListUsersAsync(UserListQuery query, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var users = dbContext.Users.AsNoTracking().Apply(query, utcNow);
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = $"%{query.Text.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%";
            users = users.Where(u => EF.Functions.ILike(u.Email, pattern) || EF.Functions.ILike(u.FirstName + " " + u.LastName, pattern));
        }

        var total = await users.CountAsync(cancellationToken);
        var items = await users.OrderBy(u => u.Role).ThenBy(u => u.LastName).ThenBy(u => u.FirstName)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> EmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
        userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await dbContext.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Email, cancellationToken);

    public void Add(AdminAuditEntry entry) => dbContext.AdminAudit.Add(entry);

    public async Task<(IReadOnlyList<AdminAuditEntry> Items, int TotalCount)> ListAuditAsync(AdminAuditQuery query, CancellationToken cancellationToken = default)
    {
        var entries = dbContext.AdminAudit.AsNoTracking().Apply(query);
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = $"%{query.Text.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%";
            entries = entries.Where(e => EF.Functions.ILike(e.Action, pattern) || EF.Functions.ILike(e.Path, pattern) || (e.Details != null && EF.Functions.ILike(e.Details, pattern)));
        }

        var total = await entries.CountAsync(cancellationToken);
        var items = await entries.OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public void Add(PrivacyRequest request) => dbContext.PrivacyRequests.Add(request);

    public async Task<(IReadOnlyList<PrivacyRequest> Items, int TotalCount)> ListPrivacyRequestsAsync(PrivacyRequestQuery query, CancellationToken cancellationToken = default)
    {
        var requests = dbContext.PrivacyRequests.AsNoTracking().Apply(query);
        var total = await requests.CountAsync(cancellationToken);
        var items = await requests.OrderByDescending(r => r.AtUtc).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyList<ConsentCount>> CountLatestConsentsAsync(CancellationToken cancellationToken = default)
    {
        var decisions = await dbContext.Users.AsNoTracking()
            .SelectMany(u => u.Consents.Select(c => new { UserId = u.Id, c.Type, c.Version, c.Granted, c.RecordedAt }))
            .ToListAsync(cancellationToken);
        return decisions
            .GroupBy(d => (d.UserId, d.Type))
            .Select(g => g.OrderByDescending(d => d.RecordedAt).First())
            .GroupBy(d => (d.Type, d.Version, d.Granted))
            .Select(g => new ConsentCount(g.Key.Type, g.Key.Version, g.Key.Granted, g.Count()))
            .ToList();
    }

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

internal sealed class AdminAuditEntryConfiguration : IEntityTypeConfiguration<AdminAuditEntry>
{
    public void Configure(EntityTypeBuilder<AdminAuditEntry> builder)
    {
        builder.ToTable("admin_audit");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Action).HasMaxLength(200).IsRequired();
        builder.Property(e => e.Method).HasMaxLength(10).IsRequired();
        builder.Property(e => e.Path).HasMaxLength(400).IsRequired();
        builder.Property(e => e.Details).HasMaxLength(4000);
        builder.Property(e => e.CorrelationId).HasMaxLength(64);
        builder.Ignore(e => e.Succeeded);
        builder.HasIndex(e => e.AtUtc);
        builder.HasIndex(e => e.ActorId);
    }
}

internal sealed class PrivacyRequestConfiguration : IEntityTypeConfiguration<PrivacyRequest>
{
    public void Configure(EntityTypeBuilder<PrivacyRequest> builder)
    {
        builder.ToTable("privacy_requests");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.Detail).HasMaxLength(500);
        builder.HasIndex(r => r.AtUtc);
        builder.HasIndex(r => r.SubjectId);
    }
}
