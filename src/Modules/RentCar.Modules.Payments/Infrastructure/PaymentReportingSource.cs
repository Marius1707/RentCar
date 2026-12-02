using Microsoft.EntityFrameworkCore;
using RentCar.Modules.Payments.Domain;
using RentCar.Modules.Payments.Infrastructure.Persistence;

namespace RentCar.Modules.Payments.Infrastructure;

/// <summary>Snapshot of the money moved and the invoices issued, for rebuilding Reporting's read model (Shared <see cref="IPaymentReportingSource"/>).</summary>
internal sealed class PaymentReportingSource(PaymentsDbContext db) : IPaymentReportingSource
{
    private static readonly PaymentStatus[] Settled = [PaymentStatus.Completed, PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded];

    public async Task<IReadOnlyList<CashMovementSnapshot>> ListCashMovementsAsync(CancellationToken cancellationToken = default)
    {
        var payments = await db.Payments.AsNoTracking()
            .Where(p => Settled.Contains(p.Status) && p.CompletedAt != null)
            .Select(p => new CashMovementSnapshot(p.Id, CashMovementKinds.Payment, p.BookingId, p.PartnerId, p.Amount, p.Currency, p.Method.ToString(), p.CompletedAt!.Value))
            .ToListAsync(cancellationToken);
        var refunds = await db.Refunds.AsNoTracking()
            .Where(r => r.Status == RefundStatus.Completed && r.CompletedAt != null)
            .Select(r => new CashMovementSnapshot(r.Id, CashMovementKinds.Refund, r.BookingId, r.PartnerId, r.Amount, r.Currency, r.Method.ToString(), r.CompletedAt!.Value))
            .ToListAsync(cancellationToken);
        var captures = await db.Deposits.AsNoTracking()
            .Where(d => d.CapturedAmount > 0 && d.ReleasedAt != null)
            .Select(d => new CashMovementSnapshot(d.Id, CashMovementKinds.DepositCapture, d.BookingId, d.PartnerId, d.CapturedAmount, d.Currency, d.Method.ToString(), d.ReleasedAt!.Value))
            .ToListAsync(cancellationToken);
        return [.. payments, .. refunds, .. captures];
    }

    public async Task<IReadOnlyList<InvoiceSnapshot>> ListInvoicesAsync(CancellationToken cancellationToken = default) =>
        (await db.Invoices.AsNoTracking().ToListAsync(cancellationToken))
        .Select(i => new InvoiceSnapshot(i.Id, i.PartnerId, i.BookingId, i.CustomerId, i.Number, i.Type.ToString(), i.TotalGross, i.Currency, i.IssuedAt))
        .ToList();
}
