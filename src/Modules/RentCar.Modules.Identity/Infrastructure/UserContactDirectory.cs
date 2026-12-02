using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Modules.Identity.Infrastructure.Persistence;
using RentCar.Shared.Auth;

namespace RentCar.Modules.Identity.Infrastructure;

/// <summary>Implements the Shared <see cref="IUserContactDirectory"/>: who a notification goes to and in which language.</summary>
internal sealed class UserContactDirectory(IdentityDbContext dbContext) : IUserContactDirectory
{
    public async Task<UserContact?> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        return user is null ? null : ToContact(user);
    }

    public async Task<IReadOnlyList<UserContact>> ListStaffAsync(Guid? partnerId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default)
    {
        var wanted = roles.Select(r => Enum.TryParse<UserRole>(r, ignoreCase: true, out var role) ? role : (UserRole?)null)
            .Where(r => r is not null and not UserRole.Client).Select(r => r!.Value).ToList();

        var users = await dbContext.Users.AsNoTracking()
            .Where(u => u.IsActive && wanted.Contains(u.Role) && (u.Role == UserRole.Admin || u.PartnerId == partnerId))
            .OrderBy(u => u.Email)
            .ToListAsync(cancellationToken);
        return users.Select(ToContact).ToList();
    }

    private static UserContact ToContact(User u) =>
        new(u.Id, $"{u.FirstName} {u.LastName}", u.Email, u.ClientProfile?.Phone, u.PreferredLanguage, u.Role.ToString(), u.PartnerId, u.IsActive);
}
