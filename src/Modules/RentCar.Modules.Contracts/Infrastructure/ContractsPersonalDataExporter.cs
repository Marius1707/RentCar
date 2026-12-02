using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Contracts.Infrastructure.Persistence;

namespace RentCar.Modules.Contracts.Infrastructure;

/// <summary>
/// Contracts' part of a client's data export: the contracts, their versions and signatures (time, method, IP). Signed contracts
/// are kept after an erasure (evidence of the agreement, statute of limitations); they hold only masked OTP destinations.
/// </summary>
internal sealed class ContractsPersonalDataExporter(ContractsDbContext db) : IPersonalDataExporter
{
    public string Section => "contracts";

    public async Task<object?> ExportAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        var contracts = await db.Contracts.AsNoTracking().Where(c => c.CustomerId == customerId).ToListAsync(cancellationToken);
        if (contracts.Count == 0) return null;
        var ids = contracts.Select(c => c.Id).ToList();
        var signatures = await db.Signatures.AsNoTracking().Where(s => ids.Contains(s.ContractId)).ToListAsync(cancellationToken);
        return contracts.Select(c => new
        {
            c.Id, c.Number, c.BookingId, status = c.Status.ToString(), version = c.CurrentVersion, c.CreatedAt,
            signatures = signatures.Where(s => s.ContractId == c.Id).Select(s => new { s.Id, s.Method, s.SignedAt, s.IpAddress, s.UserAgent })
        }).ToList();
    }
}
