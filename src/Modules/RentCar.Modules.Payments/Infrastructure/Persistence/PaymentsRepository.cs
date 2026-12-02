using Microsoft.EntityFrameworkCore;
using Npgsql;
using RentCar.Modules.Payments.Application;
using RentCar.Modules.Payments.Domain;
using RentCar.Modules.Payments.Domain.Invoicing;
using RentCar.Shared.Results;

namespace RentCar.Modules.Payments.Infrastructure.Persistence;

internal sealed class PaymentsRepository(PaymentsDbContext db) : IPaymentsRepository
{
    public Task<Payment?> GetPaymentAsync(Guid id, CancellationToken ct = default) => db.Payments.FirstOrDefaultAsync(p => p.Id == id, ct);

    public async Task<IReadOnlyList<Payment>> ListPaymentsForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        await db.Payments.Where(p => p.BookingId == bookingId).OrderBy(p => p.CreatedAt).ToListAsync(ct);

    public Task<string?> GetCardTokenForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        db.Payments.Where(p => p.BookingId == bookingId && p.Method == PaymentMethod.Card && p.CardToken != null && p.Status != PaymentStatus.Failed)
            .OrderByDescending(p => p.CompletedAt).Select(p => p.CardToken).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<Payment>> ListPendingPaymentsAsync(Guid? partnerId, CancellationToken ct = default) =>
        await db.Payments.AsNoTracking().Where(p => p.Status == PaymentStatus.Pending && (partnerId == null || p.PartnerId == partnerId))
            .OrderBy(p => p.CreatedAt).ToListAsync(ct);

    public Task<Deposit?> GetDepositAsync(Guid id, CancellationToken ct = default) => db.Deposits.FirstOrDefaultAsync(d => d.Id == id, ct);

    public async Task<IReadOnlyList<Deposit>> ListDepositsForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        await db.Deposits.AsNoTracking().Where(d => d.BookingId == bookingId).OrderBy(d => d.HeldAt).ToListAsync(ct);

    public Task<Refund?> GetRefundAsync(Guid id, CancellationToken ct = default) => db.Refunds.FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<IReadOnlyList<Refund>> ListRefundsForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        await db.Refunds.AsNoTracking().Where(r => r.BookingId == bookingId).OrderBy(r => r.CreatedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<Refund>> ListPendingRefundsAsync(Guid? partnerId, CancellationToken ct = default) =>
        await db.Refunds.AsNoTracking().Where(r => r.Status == RefundStatus.Pending && (partnerId == null || r.PartnerId == partnerId))
            .OrderBy(r => r.CreatedAt).ToListAsync(ct);

    public Task<Invoice?> GetInvoiceAsync(Guid id, CancellationToken ct = default) => db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct);

    public Task<bool> InvoiceExistsForSourceAsync(string sourceReference, CancellationToken ct = default) =>
        db.Invoices.AnyAsync(i => i.SourceReference == sourceReference, ct);

    public Task<bool> InvoiceExistsAsync(Guid bookingId, InvoiceType type, CancellationToken ct = default) =>
        db.Invoices.AnyAsync(i => i.BookingId == bookingId && i.Type == type, ct);

    public Task<bool> MonthlyInvoiceExistsAsync(Guid partnerId, Guid corporateAccountId, DateOnly periodFrom, CancellationToken ct = default) =>
        db.Invoices.AnyAsync(i => i.Type == InvoiceType.MonthlyB2B && i.PartnerId == partnerId && i.CorporateAccountId == corporateAccountId && i.PeriodFrom == periodFrom, ct);

    public async Task<IReadOnlyList<Invoice>> ListInvoicesAsync(Guid? partnerId, Guid? customerId, Guid? corporateAccountId, InvoiceType? type, CancellationToken ct = default)
    {
        var invoices = db.Invoices.AsNoTracking();
        if (partnerId is { } p) invoices = invoices.Where(i => i.PartnerId == p);
        if (customerId is { } c) invoices = invoices.Where(i => i.CustomerId == c);
        if (corporateAccountId is { } a) invoices = invoices.Where(i => i.CorporateAccountId == a);
        if (type is { } t) invoices = invoices.Where(i => i.Type == t);
        return await invoices.OrderByDescending(i => i.IssuedAt).Take(500).ToListAsync(ct);
    }

    public Task<InvoiceSequence?> GetSequenceAsync(Guid partnerId, int year, CancellationToken ct = default) =>
        db.InvoiceSequences.FirstOrDefaultAsync(s => s.PartnerId == partnerId && s.Year == year, ct);

    public Task<bool> BillableItemsExistAsync(Guid bookingId, string source, CancellationToken ct = default) =>
        db.BillableItems.AnyAsync(i => i.BookingId == bookingId && i.Source == source, ct);

    public async Task<IReadOnlyList<BillableItem>> ListUnbilledItemsAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct = default) =>
        await db.BillableItems.Where(i => i.InvoiceId == null && i.OccurredAt >= fromUtc && i.OccurredAt < toUtc).ToListAsync(ct);

    public void Add(object entity) => db.Add(entity);

    public async Task<Result> SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Error.Conflict("Payments.ConcurrencyConflict", "The record was modified concurrently. Try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            db.ChangeTracker.Clear();
            return Error.Conflict("Payments.Duplicate", $"Duplicate record ({pg.ConstraintName}).");
        }
    }
}
