using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Partners.Application;
using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Shared.Results;

namespace RentCar.Modules.Partners.Infrastructure.Persistence;

internal sealed class PartnerRepository(PartnersDbContext dbContext) : IPartnerRepository
{
    public Task<Partner?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Partners.Include(p => p.Locations).FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<bool> IdnoExistsAsync(string idno, CancellationToken cancellationToken = default) =>
        dbContext.Partners.AnyAsync(p => p.Idno == idno, cancellationToken);

    public async Task<(IReadOnlyList<Partner> Items, int TotalCount)> ListAsync(PartnerListQuery query, CancellationToken cancellationToken = default)
    {
        var partners = dbContext.Partners.AsNoTracking();

        if (query.PartnerId is { } partnerId) partners = partners.Where(p => p.Id == partnerId);
        if (query.Status is { } status) partners = partners.Where(p => p.Status == status);
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = $"%{query.Text.Trim()}%";
            partners = partners.Where(p => EF.Functions.ILike(p.Name, pattern) || EF.Functions.ILike(p.Idno, pattern));
        }

        var total = await partners.CountAsync(cancellationToken);
        var items = await partners
            .Include(p => p.Locations)
            .OrderBy(p => p.Name)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public void Add(Partner partner) => dbContext.Partners.Add(partner);

    public void Remove(Partner partner) => dbContext.Partners.Remove(partner);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict("Partners.ConcurrencyConflict", "The partner was modified by someone else. Reload and try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Error.Conflict("Partners.Duplicate", "A partner with the same IDNO already exists.");
        }
    }
}
