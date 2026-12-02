using RentCar.Modules.Payments.Application.Invoicing;
using RentCar.Modules.Payments.Domain;
using RentCar.Modules.Payments.Domain.Invoicing;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Payments.Application;

public sealed record PaymentDto(Guid Id, Guid BookingId, Guid PartnerId, decimal Amount, string Currency, PaymentMethod Method, PaymentStatus Status,
    string Description, string? ExternalReference, string? Gateway, string? FailureCode, decimal RefundedAmount, DateTime CreatedAt, DateTime? CompletedAt);

public sealed record DepositDto(Guid Id, Guid BookingId, decimal Amount, decimal CapturedAmount, string Currency, PaymentMethod Method,
    DepositStatus Status, string ExternalReference, DateTime HeldAt, DateTime? ReleasedAt);

public sealed record RefundDto(Guid Id, Guid PaymentId, Guid BookingId, Guid PartnerId, decimal Amount, string Currency, PaymentMethod Method,
    RefundStatus Status, string Reason, string? ExternalReference, DateTime CreatedAt, DateTime? CompletedAt);

public sealed record BookingPaymentsDto(Guid BookingId, IReadOnlyList<PaymentDto> Payments, IReadOnlyList<DepositDto> Deposits, IReadOnlyList<RefundDto> Refunds);

public sealed record InvoiceLineDto(string Description, decimal Quantity, decimal UnitPrice, decimal NetAmount, decimal VatAmount, decimal GrossAmount);

public sealed record InvoiceDto(Guid Id, Guid PartnerId, string Number, InvoiceType Type, DateOnly IssueDate, string SellerName, string BuyerName,
    Guid? BookingId, DateOnly? PeriodFrom, DateOnly? PeriodTo, string Currency, decimal VatRate,
    decimal TotalNet, decimal TotalVat, decimal TotalGross, IReadOnlyList<InvoiceLineDto> Lines, string? Note);

public sealed record MonthRequest(int Year, int Month);

public sealed record InvoicePdf(string FileName, byte[] Content);

internal static class PaymentMappings
{
    public static PaymentDto ToDto(this Payment p) => new(p.Id, p.BookingId, p.PartnerId, p.Amount, p.Currency, p.Method, p.Status, p.Description,
        p.ExternalReference, p.Gateway, p.FailureCode, p.RefundedAmount, p.CreatedAt, p.CompletedAt);

    public static DepositDto ToDto(this Deposit d) => new(d.Id, d.BookingId, d.Amount, d.CapturedAmount, d.Currency, d.Method, d.Status,
        d.ExternalReference, d.HeldAt, d.ReleasedAt);

    public static RefundDto ToDto(this Refund r) => new(r.Id, r.PaymentId, r.BookingId, r.PartnerId, r.Amount, r.Currency, r.Method, r.Status, r.Reason,
        r.ExternalReference, r.CreatedAt, r.CompletedAt);

    public static InvoiceDto ToDto(this Invoice i) => new(i.Id, i.PartnerId, i.Number, i.Type, i.IssueDate, i.SellerName, i.BuyerName, i.BookingId,
        i.PeriodFrom, i.PeriodTo, i.Currency, i.VatRate, i.TotalNet, i.TotalVat, i.TotalGross,
        i.Lines.Select(l => new InvoiceLineDto(l.Description, l.Quantity, l.UnitPrice, l.NetAmount, l.VatAmount, l.GrossAmount)).ToList(), i.Note);
}

/// <summary>Read side for clients and staff, with ownership / tenant checks.</summary>
public interface IPaymentQueryService
{
    Task<Result<BookingPaymentsDto>> GetBookingPaymentsAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<InvoiceDto>>> ListMyInvoicesAsync(CancellationToken cancellationToken = default);

    Task<Result<InvoicePdf>> GetInvoicePdfAsync(Guid invoiceId, CancellationToken cancellationToken = default);
}

internal sealed class PaymentQueryService(
    IPaymentsRepository repository,
    ICustomerDirectory customers,
    ICurrentUser currentUser,
    IInvoicePdfRenderer pdf) : IPaymentQueryService
{
    public async Task<Result<BookingPaymentsDto>> GetBookingPaymentsAsync(Guid bookingId, CancellationToken cancellationToken = default)
    {
        var payments = await repository.ListPaymentsForBookingAsync(bookingId, cancellationToken);
        var deposits = await repository.ListDepositsForBookingAsync(bookingId, cancellationToken);
        var refunds = await repository.ListRefundsForBookingAsync(bookingId, cancellationToken);

        var owner = payments.Select(p => (p.PartnerId, p.CustomerId)).Concat(deposits.Select(d => (d.PartnerId, d.CustomerId))).FirstOrDefault();
        if (owner != default && !CanSee(owner.PartnerId, owner.CustomerId, null))
        {
            return PaymentErrors.NotFound("Booking", bookingId);
        }

        return new BookingPaymentsDto(bookingId,
            payments.Select(p => p.ToDto()).ToList(), deposits.Select(d => d.ToDto()).ToList(), refunds.Select(r => r.ToDto()).ToList());
    }

    public async Task<Result<IReadOnlyList<InvoiceDto>>> ListMyInvoicesAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId) return PaymentErrors.Forbidden;

        var own = await repository.ListInvoicesAsync(null, userId, null, null, cancellationToken);
        var customer = await customers.GetCustomerAsync(userId, cancellationToken);
        var corporate = customer?.CorporateAccountId is { } accountId
            ? await repository.ListInvoicesAsync(null, null, accountId, InvoiceType.MonthlyB2B, cancellationToken)
            : [];

        return Result.Success<IReadOnlyList<InvoiceDto>>(own.Concat(corporate).OrderByDescending(i => i.IssuedAt).Select(i => i.ToDto()).ToList());
    }

    public async Task<Result<InvoicePdf>> GetInvoicePdfAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        var invoice = await repository.GetInvoiceAsync(invoiceId, cancellationToken);
        if (invoice is null) return PaymentErrors.NotFound("Invoice", invoiceId);

        var corporateAccountId = currentUser.UserId is { } userId && invoice.CorporateAccountId is not null
            ? (await customers.GetCustomerAsync(userId, cancellationToken))?.CorporateAccountId
            : null;

        if (!CanSee(invoice.PartnerId, invoice.CustomerId, invoice.CorporateAccountId is not null && invoice.CorporateAccountId == corporateAccountId))
        {
            return PaymentErrors.NotFound("Invoice", invoiceId);
        }

        return new InvoicePdf($"{invoice.Number}.pdf", pdf.Render(invoice));
    }

    /// <summary>Client: own records (or its company's). Staff: its company (tenant rule). Admin: everything.</summary>
    private bool CanSee(Guid partnerId, Guid? customerId, bool? sameCorporateAccount) =>
        currentUser.Role == UserRole.Client
            ? customerId == currentUser.UserId || sameCorporateAccount == true
            : currentUser.CanAccessPartner(partnerId);
}

/// <summary>Operator back-office for money. Controllers get it through <see cref="TenantPaymentOperatorServiceProxy"/>.</summary>
public interface IPaymentOperatorService
{
    Task<Result<PaymentDto>> GetPaymentAsync(Guid paymentId, CancellationToken cancellationToken = default);

    Task<Result<PaymentDto>> ConfirmPaymentAsync(Guid paymentId, CancellationToken cancellationToken = default);

    Task<Result<RefundDto>> GetRefundAsync(Guid refundId, CancellationToken cancellationToken = default);

    Task<Result<RefundDto>> ConfirmRefundAsync(Guid refundId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<PaymentDto>>> ListPendingPaymentsAsync(Guid? partnerId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<RefundDto>>> ListPendingRefundsAsync(Guid? partnerId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<InvoiceDto>>> ListInvoicesAsync(Guid? partnerId, InvoiceType? type, CancellationToken cancellationToken = default);

    /// <summary>Runs the monthly B2B invoicing for a month now (normally the background job does it).</summary>
    Task<Result<int>> IssueMonthlyB2BAsync(MonthRequest request, CancellationToken cancellationToken = default);
}

internal sealed class PaymentOperatorService(
    IPaymentsRepository repository,
    InvoiceIssuer issuer,
    ICurrentUser currentUser,
    IClock clock) : IPaymentOperatorService
{
    public async Task<Result<PaymentDto>> GetPaymentAsync(Guid paymentId, CancellationToken cancellationToken = default)
    {
        var payment = await repository.GetPaymentAsync(paymentId, cancellationToken);
        return payment is null ? PaymentErrors.NotFound("Payment", paymentId) : payment.ToDto();
    }

    public async Task<Result<PaymentDto>> ConfirmPaymentAsync(Guid paymentId, CancellationToken cancellationToken = default)
    {
        var payment = await repository.GetPaymentAsync(paymentId, cancellationToken);
        if (payment is null) return PaymentErrors.NotFound("Payment", paymentId);

        var confirmed = payment.Confirm(currentUser.UserId ?? Guid.Empty, clock.UtcNow);
        if (confirmed.IsFailure) return confirmed.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : payment.ToDto();
    }

    public async Task<Result<RefundDto>> GetRefundAsync(Guid refundId, CancellationToken cancellationToken = default)
    {
        var refund = await repository.GetRefundAsync(refundId, cancellationToken);
        return refund is null ? PaymentErrors.NotFound("Refund", refundId) : refund.ToDto();
    }

    public async Task<Result<RefundDto>> ConfirmRefundAsync(Guid refundId, CancellationToken cancellationToken = default)
    {
        var refund = await repository.GetRefundAsync(refundId, cancellationToken);
        if (refund is null) return PaymentErrors.NotFound("Refund", refundId);

        var confirmed = refund.Confirm(currentUser.UserId ?? Guid.Empty, clock.UtcNow);
        if (confirmed.IsFailure) return confirmed.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : refund.ToDto();
    }

    public async Task<Result<IReadOnlyList<PaymentDto>>> ListPendingPaymentsAsync(Guid? partnerId, CancellationToken cancellationToken = default) =>
        Result.Success<IReadOnlyList<PaymentDto>>((await repository.ListPendingPaymentsAsync(partnerId, cancellationToken)).Select(p => p.ToDto()).ToList());

    public async Task<Result<IReadOnlyList<RefundDto>>> ListPendingRefundsAsync(Guid? partnerId, CancellationToken cancellationToken = default) =>
        Result.Success<IReadOnlyList<RefundDto>>((await repository.ListPendingRefundsAsync(partnerId, cancellationToken)).Select(r => r.ToDto()).ToList());

    public async Task<Result<IReadOnlyList<InvoiceDto>>> ListInvoicesAsync(Guid? partnerId, InvoiceType? type, CancellationToken cancellationToken = default) =>
        Result.Success<IReadOnlyList<InvoiceDto>>((await repository.ListInvoicesAsync(partnerId, null, null, type, cancellationToken)).Select(i => i.ToDto()).ToList());

    public async Task<Result<int>> IssueMonthlyB2BAsync(MonthRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Month is < 1 or > 12 || request.Year is < 2000 or > 2100)
        {
            return Error.Validation("Payments.InvalidMonth", "Year and month are not valid.");
        }

        return await issuer.IssueMonthlyB2BAsync(request.Year, request.Month, cancellationToken);
    }
}

/// <summary>
/// PROXY (spec §12, #9) — the multi-tenant protection proxy, as in the other modules. Admin: everything.
/// Operator: only its company's payments, refunds and invoices (others → 404). Monthly invoicing run: Admin only.
/// </summary>
internal sealed class TenantPaymentOperatorServiceProxy(IPaymentOperatorService inner, ICurrentUser currentUser) : IPaymentOperatorService
{
    public async Task<Result<PaymentDto>> GetPaymentAsync(Guid id, CancellationToken ct = default) =>
        await CheckPaymentAsync(id, ct) is { } error ? error : await inner.GetPaymentAsync(id, ct);

    public async Task<Result<PaymentDto>> ConfirmPaymentAsync(Guid id, CancellationToken ct = default) =>
        await CheckPaymentAsync(id, ct) is { } error ? error : await inner.ConfirmPaymentAsync(id, ct);

    public async Task<Result<RefundDto>> GetRefundAsync(Guid id, CancellationToken ct = default) =>
        await CheckRefundAsync(id, ct) is { } error ? error : await inner.GetRefundAsync(id, ct);

    public async Task<Result<RefundDto>> ConfirmRefundAsync(Guid id, CancellationToken ct = default) =>
        await CheckRefundAsync(id, ct) is { } error ? error : await inner.ConfirmRefundAsync(id, ct);

    public Task<Result<IReadOnlyList<PaymentDto>>> ListPendingPaymentsAsync(Guid? partnerId, CancellationToken ct = default) =>
        Scope(partnerId) is var (ok, scoped) && ok ? inner.ListPendingPaymentsAsync(scoped, ct) : Task.FromResult<Result<IReadOnlyList<PaymentDto>>>(PaymentErrors.Forbidden);

    public Task<Result<IReadOnlyList<RefundDto>>> ListPendingRefundsAsync(Guid? partnerId, CancellationToken ct = default) =>
        Scope(partnerId) is var (ok, scoped) && ok ? inner.ListPendingRefundsAsync(scoped, ct) : Task.FromResult<Result<IReadOnlyList<RefundDto>>>(PaymentErrors.Forbidden);

    public Task<Result<IReadOnlyList<InvoiceDto>>> ListInvoicesAsync(Guid? partnerId, InvoiceType? type, CancellationToken ct = default) =>
        Scope(partnerId) is var (ok, scoped) && ok ? inner.ListInvoicesAsync(scoped, type, ct) : Task.FromResult<Result<IReadOnlyList<InvoiceDto>>>(PaymentErrors.Forbidden);

    public Task<Result<int>> IssueMonthlyB2BAsync(MonthRequest request, CancellationToken ct = default) =>
        currentUser.IsAdmin() ? inner.IssueMonthlyB2BAsync(request, ct) : Task.FromResult<Result<int>>(PaymentErrors.Forbidden);

    /// <summary>Admin keeps its filter; an operator is always scoped to its own company.</summary>
    private (bool Allowed, Guid? PartnerId) Scope(Guid? requested) =>
        currentUser.IsAdmin() ? (true, requested)
        : currentUser.IsInRole(UserRole.Operator) && currentUser.PartnerId is { } own ? (true, own)
        : (false, null);

    private async Task<Error?> CheckPaymentAsync(Guid id, CancellationToken ct)
    {
        if (!IsStaff) return PaymentErrors.Forbidden;
        var payment = await inner.GetPaymentAsync(id, ct);
        if (payment.IsFailure) return payment.Error;
        return currentUser.CanAccessPartner(payment.Value.PartnerId) ? null : PaymentErrors.NotFound("Payment", id);
    }

    private async Task<Error?> CheckRefundAsync(Guid id, CancellationToken ct)
    {
        if (!IsStaff) return PaymentErrors.Forbidden;
        var refund = await inner.GetRefundAsync(id, ct);
        if (refund.IsFailure) return refund.Error;
        return currentUser.CanAccessPartner(refund.Value.PartnerId) ? null : PaymentErrors.NotFound("Refund", id);
    }

    private bool IsStaff => currentUser.IsInRole(UserRole.Admin, UserRole.Operator);
}
