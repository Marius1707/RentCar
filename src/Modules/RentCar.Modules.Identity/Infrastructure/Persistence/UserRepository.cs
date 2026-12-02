using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Identity.Infrastructure.Persistence;

internal sealed class UserRepository(IdentityDbContext dbContext) : IUserRepository
{
    private IQueryable<User> UsersWithTokens => dbContext.Users.Include(u => u.RefreshTokens);

    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        UsersWithTokens.FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        UsersWithTokens.FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

    public Task<User?> GetByRefreshTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        UsersWithTokens.FirstOrDefaultAsync(u => u.RefreshTokens.Any(t => t.TokenHash == tokenHash), cancellationToken);

    public Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        dbContext.Users.AnyAsync(u => u.Email == normalizedEmail, cancellationToken);

    public Task<bool> IdnpExistsAsync(string idnp, Guid? excludeUserId, CancellationToken cancellationToken = default) =>
        dbContext.Users.AnyAsync(
            u => u.ClientProfile != null && u.ClientProfile.Idnp == idnp && (excludeUserId == null || u.Id != excludeUserId),
            cancellationToken);

    public async Task<(IReadOnlyList<User> Items, int TotalCount)> ListClientsAsync(ClientListQuery query, CancellationToken cancellationToken = default)
    {
        var clients = dbContext.Users.AsNoTracking().Where(u => u.Role == UserRole.Client && u.ClientProfile != null);

        if (query.VerificationStatus is { } status)
        {
            clients = clients.Where(u => u.ClientProfile!.VerificationStatus == status);
        }

        if (query.IsBlacklisted is { } blacklisted)
        {
            clients = clients.Where(u => u.ClientProfile!.IsBlacklisted == blacklisted);
        }

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = $"%{query.Text.Trim()}%";
            clients = clients.Where(u =>
                EF.Functions.ILike(u.Email, pattern) ||
                EF.Functions.ILike(u.FirstName, pattern) ||
                EF.Functions.ILike(u.LastName, pattern) ||
                EF.Functions.ILike(u.ClientProfile!.Idnp, pattern));
        }

        var total = await clients.CountAsync(cancellationToken);
        var items = await clients
            .OrderBy(u => u.LastName).ThenBy(u => u.FirstName)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public void Add(User user) => dbContext.Users.Add(user);

    public Task<bool> LoyaltyAwardedAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        dbContext.LoyaltyTransactions.AnyAsync(t => t.BookingId == bookingId, cancellationToken);

    public void AddLoyaltyTransaction(LoyaltyTransaction transaction) => dbContext.LoyaltyTransactions.Add(transaction);

    public Task<CorporateAccount?> GetCorporateAccountAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.CorporateAccounts.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

    public async Task<IReadOnlyList<CorporateAccount>> ListCorporateAccountsAsync(CancellationToken cancellationToken = default) =>
        await dbContext.CorporateAccounts.AsNoTracking().OrderBy(a => a.CompanyName).ToListAsync(cancellationToken);

    public Task<bool> CorporateIdnoExistsAsync(string idno, CancellationToken cancellationToken = default) =>
        dbContext.CorporateAccounts.AnyAsync(a => a.Idno == idno, cancellationToken);

    public async Task<IReadOnlyList<User>> ListCorporateDriversAsync(Guid corporateAccountId, CancellationToken cancellationToken = default) =>
        await dbContext.Users.AsNoTracking()
            .Where(u => u.ClientProfile != null && u.ClientProfile.CorporateAccountId == corporateAccountId)
            .OrderBy(u => u.LastName)
            .ToListAsync(cancellationToken);

    public void AddCorporateAccount(CorporateAccount account) => dbContext.CorporateAccounts.Add(account);

    public async Task<IReadOnlyList<User>> ListClientsWithDocumentPhotosAsync(CancellationToken cancellationToken = default) =>
        await UsersWithTokens.Where(u => u.Role == UserRole.Client && u.DocumentPhotos.Any()).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<LoyaltyTransaction>> ListLoyaltyTransactionsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await dbContext.LoyaltyTransactions.AsNoTracking().Where(t => t.UserId == userId).OrderBy(t => t.CreatedAt).ToListAsync(cancellationToken);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict("Identity.ConcurrencyConflict", "The user was modified concurrently. Try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Error.Conflict("Identity.Duplicate", "A user with the same email or IDNP already exists.");
        }
    }
}
