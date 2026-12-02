using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentCar.Modules.Payments.Application;
using RentCar.Modules.Payments.Domain.Invoicing;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Payments.Api;

/// <summary>Payments and invoices seen by clients (own) and staff (their company).</summary>
[ApiController]
[Route("api/payments")]
[Produces("application/json")]
[Authorize]
public sealed class PaymentsController(IPaymentQueryService queries) : ControllerBase
{
    /// <summary>Payments, deposits and refunds of a booking.</summary>
    [HttpGet("bookings/{bookingId:guid}")]
    [ProducesResponseType<BookingPaymentsDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ForBooking(Guid bookingId, CancellationToken ct) => Respond(await queries.GetBookingPaymentsAsync(bookingId, ct));

    /// <summary>The client's invoices (and the monthly invoices of its company, for B2B drivers).</summary>
    [HttpGet("my-invoices")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<IReadOnlyList<InvoiceDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> MyInvoices(CancellationToken ct) => Respond(await queries.ListMyInvoicesAsync(ct));

    [HttpGet("invoices/{invoiceId:guid}/pdf")]
    [Produces("application/pdf", "application/json")]
    public async Task<IActionResult> InvoicePdf(Guid invoiceId, CancellationToken ct)
    {
        var result = await queries.GetInvoicePdfAsync(invoiceId, ct);
        return result.IsSuccess ? File(result.Value.Content, "application/pdf", result.Value.FileName) : result.Error.ToProblem();
    }

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>Operator back-office: confirm cash / transfers received and refunds paid out, invoices, monthly B2B run.</summary>
[ApiController]
[Route("api/payments/operator")]
[Produces("application/json")]
[Authorize(Roles = Roles.AdminOrOperator)]
public sealed class OperatorPaymentsController(IPaymentOperatorService operations) : ControllerBase
{
    [HttpGet("payments/pending")]
    [ProducesResponseType<IReadOnlyList<PaymentDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PendingPayments([FromQuery] Guid? partnerId, CancellationToken ct) => Respond(await operations.ListPendingPaymentsAsync(partnerId, ct));

    /// <summary>Cash received at the counter, or bank transfer arrived.</summary>
    [HttpPost("payments/{paymentId:guid}/confirm")]
    [ProducesResponseType<PaymentDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmPayment(Guid paymentId, CancellationToken ct) => Respond(await operations.ConfirmPaymentAsync(paymentId, ct));

    [HttpGet("refunds/pending")]
    [ProducesResponseType<IReadOnlyList<RefundDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PendingRefunds([FromQuery] Guid? partnerId, CancellationToken ct) => Respond(await operations.ListPendingRefundsAsync(partnerId, ct));

    /// <summary>Cash refund handed over, or refund transfer sent.</summary>
    [HttpPost("refunds/{refundId:guid}/confirm")]
    [ProducesResponseType<RefundDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmRefund(Guid refundId, CancellationToken ct) => Respond(await operations.ConfirmRefundAsync(refundId, ct));

    [HttpGet("invoices")]
    [ProducesResponseType<IReadOnlyList<InvoiceDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Invoices([FromQuery] Guid? partnerId, [FromQuery] InvoiceType? type, CancellationToken ct) => Respond(await operations.ListInvoicesAsync(partnerId, type, ct));

    /// <summary>Issues the monthly B2B invoices for a month now (the background job does it automatically). Admin only.</summary>
    [HttpPost("b2b-invoices")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<int>(StatusCodes.Status200OK)]
    public async Task<IActionResult> MonthlyB2B(MonthRequest request, CancellationToken ct) => Respond(await operations.IssueMonthlyB2BAsync(request, ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}
