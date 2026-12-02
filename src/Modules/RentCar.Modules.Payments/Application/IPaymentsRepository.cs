using RentCar.Modules.Payments.Domain;
using RentCar.Modules.Payments.Domain.Invoicing;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Payments.Application;

public interface IPaymentsRepository
{
    Task<Payment?> GetPaymentAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Payment>> ListPaymentsForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);

    /// <summary>Token of the last successful card payment of the booking (to charge the same card again).</summary>
    Task<string?> GetCardTokenForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Payment>> ListPendingPaymentsAsync(Guid? partnerId, CancellationToken cancellationToken = default);

    Task<Deposit?> GetDepositAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Deposit>> ListDepositsForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<Refund?> GetRefundAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Refund>> ListRefundsForBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Refund>> ListPendingRefundsAsync(Guid? partnerId, CancellationToken cancellationToken = default);

    // Invoicing
    Task<Invoice?> GetInvoiceAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> InvoiceExistsAsync(Guid bookingId, InvoiceType type, CancellationToken cancellationToken = default);

    Task<bool> InvoiceExistsForSourceAsync(string sourceReference, CancellationToken cancellationToken = default);

    Task<bool> MonthlyInvoiceExistsAsync(Guid partnerId, Guid corporateAccountId, DateOnly periodFrom, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Invoice>> ListInvoicesAsync(Guid? partnerId, Guid? customerId, Guid? corporateAccountId, InvoiceType? type, CancellationToken cancellationToken = default);

    Task<InvoiceSequence?> GetSequenceAsync(Guid partnerId, int year, CancellationToken cancellationToken = default);

    Task<bool> BillableItemsExistAsync(Guid bookingId, string source, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BillableItem>> ListUnbilledItemsAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    void Add(object entity);

    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}
