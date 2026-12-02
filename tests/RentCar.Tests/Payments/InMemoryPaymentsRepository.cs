using RentCar.Modules.Payments.Application;
using RentCar.Modules.Payments.Domain;
using RentCar.Modules.Payments.Domain.Invoicing;
using RentCar.Shared.Results;

namespace RentCar.Tests.Payments;

internal sealed class InMemoryPaymentsRepository : IPaymentsRepository
{
    public List<object> Entities { get; } = [];

    public int Saves { get; private set; }

    private IEnumerable<T> Of<T>() => Entities.OfType<T>();

    public Task<Payment?> GetPaymentAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Of<Payment>().FirstOrDefault(p => p.Id == id));

    public Task<IReadOnlyList<Payment>> ListPaymentsForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Payment>>(Of<Payment>().Where(p => p.BookingId == bookingId).ToList());

    public Task<string?> GetCardTokenForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        Task.FromResult(Of<Payment>().LastOrDefault(p => p.BookingId == bookingId && p.CardToken != null && p.Status != PaymentStatus.Failed)?.CardToken);

    public Task<IReadOnlyList<Payment>> ListPendingPaymentsAsync(Guid? partnerId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Payment>>(Of<Payment>().Where(p => p.Status == PaymentStatus.Pending).ToList());

    public Task<Deposit?> GetDepositAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Of<Deposit>().FirstOrDefault(d => d.Id == id));

    public Task<IReadOnlyList<Deposit>> ListDepositsForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Deposit>>(Of<Deposit>().Where(d => d.BookingId == bookingId).ToList());

    public Task<Refund?> GetRefundAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Of<Refund>().FirstOrDefault(r => r.Id == id));

    public Task<IReadOnlyList<Refund>> ListRefundsForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Refund>>(Of<Refund>().Where(r => r.BookingId == bookingId).ToList());

    public Task<IReadOnlyList<Refund>> ListPendingRefundsAsync(Guid? partnerId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Refund>>(Of<Refund>().Where(r => r.Status == RefundStatus.Pending).ToList());

    public Task<Invoice?> GetInvoiceAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Of<Invoice>().FirstOrDefault(i => i.Id == id));

    public Task<bool> InvoiceExistsForSourceAsync(string sourceReference, CancellationToken ct = default) =>
        Task.FromResult(Of<Invoice>().Any(i => i.SourceReference == sourceReference));

    public Task<bool> InvoiceExistsAsync(Guid bookingId, InvoiceType type, CancellationToken ct = default) =>
        Task.FromResult(Of<Invoice>().Any(i => i.BookingId == bookingId && i.Type == type));

    public Task<bool> MonthlyInvoiceExistsAsync(Guid partnerId, Guid corporateAccountId, DateOnly periodFrom, CancellationToken ct = default) =>
        Task.FromResult(Of<Invoice>().Any(i => i.Type == InvoiceType.MonthlyB2B && i.PartnerId == partnerId && i.CorporateAccountId == corporateAccountId && i.PeriodFrom == periodFrom));

    public Task<IReadOnlyList<Invoice>> ListInvoicesAsync(Guid? partnerId, Guid? customerId, Guid? corporateAccountId, InvoiceType? type, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Invoice>>(Of<Invoice>().Where(i =>
            (partnerId == null || i.PartnerId == partnerId) && (customerId == null || i.CustomerId == customerId) &&
            (corporateAccountId == null || i.CorporateAccountId == corporateAccountId) && (type == null || i.Type == type)).ToList());

    public Task<InvoiceSequence?> GetSequenceAsync(Guid partnerId, int year, CancellationToken ct = default) =>
        Task.FromResult(Of<InvoiceSequence>().FirstOrDefault(s => s.PartnerId == partnerId && s.Year == year));

    public Task<bool> BillableItemsExistAsync(Guid bookingId, string source, CancellationToken ct = default) =>
        Task.FromResult(Of<BillableItem>().Any(i => i.BookingId == bookingId && i.Source == source));

    public Task<IReadOnlyList<BillableItem>> ListUnbilledItemsAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<BillableItem>>(Of<BillableItem>().Where(i => i.InvoiceId == null && i.OccurredAt >= fromUtc && i.OccurredAt < toUtc).ToList());

    public void Add(object entity) => Entities.Add(entity);

    public Task<Result> SaveChangesAsync(CancellationToken ct = default)
    {
        Saves++;
        return Task.FromResult(Result.Success());
    }
}
