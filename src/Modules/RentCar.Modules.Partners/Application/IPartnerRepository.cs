using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Shared.Results;

namespace RentCar.Modules.Partners.Application;

public interface IPartnerRepository
{
    Task<Partner?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> IdnoExistsAsync(string idno, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Partner> Items, int TotalCount)> ListAsync(PartnerListQuery query, CancellationToken cancellationToken = default);

    void Add(Partner partner);

    void Remove(Partner partner);

    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}
