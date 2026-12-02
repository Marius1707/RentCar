using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Contracts.Application;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Signing;
using RentCar.Modules.Contracts.Domain.Templates;
using RentCar.Modules.Contracts.Domain.Versioning;
using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Infrastructure.Persistence;

internal sealed class ContractsRepository(ContractsDbContext db) : IContractsRepository
{
    public Task<RentalContract?> GetAsync(Guid contractId, CancellationToken cancellationToken = default) =>
        db.Contracts.AsSplitQuery().FirstOrDefaultAsync(c => c.Id == contractId, cancellationToken);

    public Task<RentalContract?> GetCurrentForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        db.Contracts.AsSplitQuery()
            .Where(c => c.BookingId == bookingId && c.Status != RentalContractStatus.Voided)
            .OrderByDescending(c => c.GeneratedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<RentalContract?> GetLatestForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        db.Contracts.AsSplitQuery()
            .Where(c => c.BookingId == bookingId)
            .OrderByDescending(c => c.GeneratedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ExistsForConfirmationAsync(Guid bookingId, DateTime confirmedAt, CancellationToken cancellationToken = default) =>
        db.Contracts.AnyAsync(c => c.BookingId == bookingId && c.SourceConfirmedAt == confirmedAt, cancellationToken);

    public void Add(RentalContract contract) => db.Contracts.Add(contract);

    public Task<ContractSequence?> GetSequenceAsync(Guid partnerId, int year, CancellationToken cancellationToken = default) =>
        db.Sequences.FirstOrDefaultAsync(s => s.PartnerId == partnerId && s.Year == year, cancellationToken);

    public void Add(ContractSequence sequence) => db.Sequences.Add(sequence);

    public Task<ContractTemplate?> GetTemplateAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        db.Templates.FirstOrDefaultAsync(t => t.PartnerId == partnerId, cancellationToken);

    public void Add(ContractTemplate template) => db.Templates.Add(template);

    public async Task<ContractHistory> GetHistoryAsync(Guid contractId, CancellationToken cancellationToken = default) =>
        new(contractId, await db.Versions.Where(m => m.ContractId == contractId).OrderBy(m => m.Version).ToListAsync(cancellationToken));

    public void AddVersions(ContractHistory history)
    {
        foreach (var memento in history.Added.Where(m => db.Entry(m).State == EntityState.Detached))
        {
            db.Versions.Add(memento);
        }
    }

    public Task<OtpChallenge?> GetChallengeAsync(Guid challengeId, CancellationToken cancellationToken = default) =>
        db.OtpChallenges.FirstOrDefaultAsync(o => o.Id == challengeId, cancellationToken);

    public async Task<IReadOnlyList<OtpChallenge>> ListPendingChallengesAsync(Guid contractId, Guid? addendumId, CancellationToken cancellationToken = default) =>
        await db.OtpChallenges
            .Where(o => o.ContractId == contractId && o.AddendumId == addendumId && o.Status == OtpStatus.Pending)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DateTime>> ListChallengeIssueTimesAsync(Guid contractId, DateTime sinceUtc, CancellationToken cancellationToken = default) =>
        await db.OtpChallenges
            .Where(o => o.ContractId == contractId && o.IssuedAt > sinceUtc)
            .OrderBy(o => o.IssuedAt)
            .Select(o => o.IssuedAt)
            .ToListAsync(cancellationToken);

    public void Add(OtpChallenge challenge) => db.OtpChallenges.Add(challenge);

    public async Task<IReadOnlyList<DateTime>> ListDocumentChallengeIssueTimesAsync(string documentType, Guid documentId, DateTime sinceUtc, CancellationToken cancellationToken = default) =>
        await db.OtpChallenges
            .Where(o => o.DocumentType == documentType && o.DocumentId == documentId && o.IssuedAt > sinceUtc)
            .OrderBy(o => o.IssuedAt)
            .Select(o => o.IssuedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OtpChallenge>> ListPendingDocumentChallengesAsync(string documentType, Guid documentId, CancellationToken cancellationToken = default) =>
        await db.OtpChallenges
            .Where(o => o.DocumentType == documentType && o.DocumentId == documentId && o.Status == OtpStatus.Pending)
            .ToListAsync(cancellationToken);

    public Task<DocumentSignature?> GetDocumentSignatureAsync(
        string documentType, Guid documentId, string contentHash, DocumentSignatureMethod method, CancellationToken cancellationToken = default) =>
        db.DocumentSignatures.FirstOrDefaultAsync(
            s => s.DocumentType == documentType && s.DocumentId == documentId && s.ContentHash == contentHash && s.Method == method, cancellationToken);

    public void Add(DocumentSignature signature) => db.DocumentSignatures.Add(signature);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict("Contracts.Concurrency", "The contract was changed by another request; try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            return Error.Conflict("Contracts.Duplicate", $"Already recorded ({pg.ConstraintName}).");
        }
    }
}
