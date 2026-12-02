using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Results;

namespace RentCar.Tests.Identity;

internal sealed class InMemoryUserRepository : IUserRepository
{
    public List<User> Users { get; } = [];

    public int SaveCount { get; private set; }

    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.FirstOrDefault(u => u.Id == id));

    public Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.FirstOrDefault(u => u.Email == normalizedEmail));

    public Task<User?> GetByRefreshTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.FirstOrDefault(u => u.RefreshTokens.Any(t => t.TokenHash == tokenHash)));

    public Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.Any(u => u.Email == normalizedEmail));

    public Task<bool> IdnpExistsAsync(string idnp, Guid? excludeUserId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.Any(u => u.ClientProfile?.Idnp == idnp && u.Id != excludeUserId));

    public Task<(IReadOnlyList<User> Items, int TotalCount)> ListClientsAsync(ClientListQuery query, CancellationToken cancellationToken = default)
    {
        var clients = Users.Where(u => u.ClientProfile is not null).ToList();
        return Task.FromResult<(IReadOnlyList<User>, int)>((clients, clients.Count));
    }

    public void Add(User user) => Users.Add(user);

    public List<LoyaltyTransaction> LoyaltyTransactions { get; } = [];

    public List<CorporateAccount> CorporateAccounts { get; } = [];

    public Task<bool> LoyaltyAwardedAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        Task.FromResult(LoyaltyTransactions.Any(t => t.BookingId == bookingId));

    public void AddLoyaltyTransaction(LoyaltyTransaction transaction) => LoyaltyTransactions.Add(transaction);

    public Task<CorporateAccount?> GetCorporateAccountAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(CorporateAccounts.FirstOrDefault(a => a.Id == id));

    public Task<IReadOnlyList<CorporateAccount>> ListCorporateAccountsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<CorporateAccount>>(CorporateAccounts);

    public Task<bool> CorporateIdnoExistsAsync(string idno, CancellationToken cancellationToken = default) =>
        Task.FromResult(CorporateAccounts.Any(a => a.Idno == idno));

    public Task<IReadOnlyList<User>> ListCorporateDriversAsync(Guid corporateAccountId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<User>>(Users.Where(u => u.ClientProfile?.CorporateAccountId == corporateAccountId).ToList());

    public void AddCorporateAccount(CorporateAccount account) => CorporateAccounts.Add(account);

    public Task<IReadOnlyList<User>> ListClientsWithDocumentPhotosAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<User>>(Users.Where(u => u.DocumentPhotos.Count > 0).ToList());

    public Task<IReadOnlyList<LoyaltyTransaction>> ListLoyaltyTransactionsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<LoyaltyTransaction>>(LoyaltyTransactions.Where(t => t.UserId == userId).ToList());

    public Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCount++;
        return Task.FromResult(Result.Success());
    }
}
