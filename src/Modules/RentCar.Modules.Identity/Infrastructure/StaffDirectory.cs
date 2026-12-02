using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Identity.Infrastructure.Persistence;
using RentCar.Shared.Auth;

namespace RentCar.Modules.Identity.Infrastructure;

/// <summary>Implements the Shared <see cref="IStaffDirectory"/>: active admins, operators and mechanics (alert recipients).</summary>
internal sealed class StaffDirectory(IdentityDbContext dbContext) : IStaffDirectory
{
    public async Task<IReadOnlyList<StaffMemberInfo>> ListStaffAsync(Guid? partnerId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default)
    {
        var wanted = roles.Select(r => Enum.TryParse<UserRole>(r, ignoreCase: true, out var role) ? role : (UserRole?)null)
            .Where(r => r is not null and not UserRole.Client).Select(r => r!.Value).ToList();

        var users = await dbContext.Users.AsNoTracking()
            .Where(u => u.IsActive && wanted.Contains(u.Role) && (u.Role == UserRole.Admin || u.PartnerId == partnerId))
            .OrderBy(u => u.Email)
            .ToListAsync(cancellationToken);

        return users.Select(u => new StaffMemberInfo(u.Id, u.Email, $"{u.FirstName} {u.LastName}", u.Role.ToString(), u.PartnerId)).ToList();
    }
}
