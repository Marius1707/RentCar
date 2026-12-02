using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Payments.Infrastructure.Persistence;
using RentCar.Shared.Events;

namespace RentCar.Modules.Payments.Infrastructure;

/// <summary>Payments' part of a client's data export: payments, refunds, deposits and invoices.</summary>
internal sealed class PaymentsPersonalDataExporter(PaymentsDbContext db) : IPersonalDataExporter
{
    public string Section => "payments";

    public async Task<object?> ExportAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        var payments = await db.Payments.AsNoTracking().Where(p => p.CustomerId == customerId).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken);
        var bookingIds = payments.Select(p => p.BookingId).Distinct().ToList();
        var refunds = await db.Refunds.AsNoTracking().Where(r => bookingIds.Contains(r.BookingId)).ToListAsync(cancellationToken);
        var deposits = await db.Deposits.AsNoTracking().Where(d => d.CustomerId == customerId).ToListAsync(cancellationToken);
        var invoices = await db.Invoices.AsNoTracking().Where(i => i.CustomerId == customerId).OrderBy(i => i.IssuedAt).ToListAsync(cancellationToken);
        if (payments.Count + deposits.Count + invoices.Count == 0) return null;

        return new
        {
            payments = payments.Select(p => new { p.Id, p.BookingId, p.Amount, p.Currency, method = p.Method.ToString(), status = p.Status.ToString(), p.Description, p.CompletedAt, p.RefundedAmount }),
            refunds = refunds.Select(r => new { r.Id, r.BookingId, r.Amount, r.Currency, status = r.Status.ToString(), r.Reason, r.CompletedAt }),
            deposits = deposits.Select(d => new { d.Id, d.BookingId, d.Amount, d.Currency, status = d.Status.ToString(), d.CapturedAmount, d.HeldAt, d.ReleasedAt }),
            invoices = invoices.Select(i => new { i.Id, i.Number, type = i.Type.ToString(), i.IssueDate, i.BookingId, i.BuyerName, i.TotalNet, i.TotalVat, i.TotalGross, i.Currency })
        };
    }
}

/// <summary>
/// Erasure of a client (Identity's outbox): the card tokens are forgotten. Payments, refunds and invoices are kept with the
/// buyer data printed on them — fiscal documents must be kept by law (Codul fiscal, Legea contabilității).
/// </summary>
internal sealed class CustomerErasedPaymentsHandler(PaymentsDbContext db) : IDomainEventHandler<CustomerErasedIntegrationEvent>
{
    public async Task HandleAsync(CustomerErasedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var payments = await db.Payments.Where(p => p.CustomerId == e.CustomerId && p.CardToken != null).ToListAsync(cancellationToken);
        if (payments.Count(p => p.ForgetCardToken()) > 0) await db.SaveChangesAsync(cancellationToken);
    }
}
