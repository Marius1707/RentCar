using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Modules.Identity.Infrastructure.Persistence;
using RentCar.Shared.Auth;
using RentCar.Shared.Time;

namespace RentCar.Modules.Identity.Infrastructure;

/// <summary>Implements the Shared <see cref="ICustomerDirectory"/> contract (verified client data for Booking, Pricing, Payments).</summary>
internal sealed class CustomerDirectory(IdentityDbContext dbContext, IClock clock) : ICustomerDirectory
{
    public async Task<CustomerInfo?> GetCustomerAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await dbContext.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId && u.Role == UserRole.Client && u.IsActive, cancellationToken);

        if (user?.ClientProfile is not { } profile)
        {
            return null;
        }

        var isCorporate = false;
        if (profile.CorporateAccountId is { } accountId)
        {
            var account = await dbContext.CorporateAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId, cancellationToken);
            isCorporate = account?.IsValidOn(clock.Today) == true;
        }

        return new CustomerInfo(
            user.Id,
            user.Email,
            $"{user.FirstName} {user.LastName}",
            profile.DateOfBirth,
            profile.LicenseIssuedOn,
            profile.LicenseCategory,
            profile.VerificationStatus switch
            {
                VerificationStatus.Approved => CustomerVerificationStatus.Approved,
                VerificationStatus.Rejected => CustomerVerificationStatus.Rejected,
                _ => CustomerVerificationStatus.Pending
            },
            profile.IsBlacklisted,
            profile.BlacklistReason,
            profile.LoyaltyTier,
            isCorporate,
            isCorporate ? profile.CorporateAccountId : null,
            profile.Phone);
    }

    public async Task<IReadOnlyList<Guid>> SearchCustomerIdsAsync(string text, int max = 200, CancellationToken cancellationToken = default)
    {
        var pattern = $"%{text.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%";
        return await dbContext.Users.AsNoTracking()
            .Where(u => u.Role == UserRole.Client && (
                EF.Functions.ILike(u.Email, pattern) ||
                EF.Functions.ILike(u.FirstName + " " + u.LastName, pattern) ||
                (u.ClientProfile != null && EF.Functions.ILike(u.ClientProfile.Phone, pattern))))
            .OrderBy(u => u.LastName)
            .Select(u => u.Id)
            .Take(max)
            .ToListAsync(cancellationToken);
    }

    public Task<CorporateAccountInfo?> GetCorporateAccountAsync(Guid corporateAccountId, CancellationToken cancellationToken = default) =>
        dbContext.CorporateAccounts.AsNoTracking()
            .Where(a => a.Id == corporateAccountId)
            .Select(a => new CorporateAccountInfo(a.Id, a.CompanyName, a.Idno, a.BillingEmail, a.BillingAddress, a.FrameworkContractNumber, a.MonthlyBilling, a.IsActive))
            .FirstOrDefaultAsync(cancellationToken);
}
