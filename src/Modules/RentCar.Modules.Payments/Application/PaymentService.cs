using Microsoft.Extensions.Options;
using RentCar.Modules.Payments.Application.Methods;
using RentCar.Modules.Payments.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Payments.Application;

public sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    /// <summary>"Maib" or "Stripe" (both simulated).</summary>
    public string Gateway { get; set; } = "Maib";

    /// <summary>Largest deposit that can be pre-authorised.</summary>
    public decimal MaxDepositAmount { get; set; } = 50_000m;

    public VatOptions Vat { get; set; } = new();
}

public sealed class VatOptions
{
    public decimal RatePercent { get; set; } = 20m;

    /// <summary>Rental prices shown to clients include VAT; invoices extract it.</summary>
    public bool PricesIncludeVat { get; set; } = true;
}

/// <summary>
/// The real <see cref="IPaymentService"/> (replaces the earlier stub — only the DI registration changed).
/// Each call picks the family of the payment method from the Abstract Factory and stores the result.
/// </summary>
internal sealed class PaymentService(
    PaymentMethodFactoryProvider families,
    IPaymentsRepository repository,
    IOptions<PaymentsOptions> options) : IPaymentService
{
    public async Task<Result<PaymentReceipt>> ChargeAsync(ChargeRequest request, CancellationToken cancellationToken = default)
    {
        var processed = await families.For(request.Method).CreateProcessor().ProcessAsync(request, cancellationToken);
        if (processed.IsFailure)
        {
            return processed.Error;
        }

        var payment = processed.Value;
        repository.Add(payment); // failed attempts are stored too (audit)
        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;

        return payment.Status switch
        {
            PaymentStatus.Completed => new PaymentReceipt(payment.Id, payment.Amount, payment.Currency, PaymentOutcome.Completed),
            PaymentStatus.Pending => new PaymentReceipt(payment.Id, payment.Amount, payment.Currency, PaymentOutcome.Pending),
            _ => PaymentErrors.Gateway(payment.FailureCode ?? "Failed", payment.FailureMessage ?? "Payment refused.")
        };
    }

    /// <summary>Refunds completed payments first (newest first), then reduces payments still pending.</summary>
    public async Task<Result> RefundAsync(Guid bookingId, decimal amount, string currency, string reason, CancellationToken cancellationToken = default)
    {
        amount = PaymentMoney.Round(amount);
        if (amount <= 0) return Result.Success();

        var payments = await repository.ListPaymentsForBookingAsync(bookingId, cancellationToken);
        var completed = payments.Where(p => p.Refundable > 0).OrderByDescending(p => p.CompletedAt).ToList();
        var pending = payments.Where(p => p.Status == PaymentStatus.Pending).OrderByDescending(p => p.CreatedAt).ToList();

        var available = completed.Sum(p => p.Refundable) + pending.Sum(p => p.Amount);
        if (amount > available) return PaymentErrors.RefundExceedsPaid(amount, available);

        var remaining = amount;
        foreach (var payment in completed)
        {
            if (remaining <= 0) break;
            var part = Math.Min(remaining, payment.Refundable);
            var refund = await families.For(payment.Method).CreateRefundHandler().RefundAsync(payment, part, reason, cancellationToken);
            if (refund.IsFailure) return refund;

            // Money already moved at the gateway: record it before trying the next payment.
            repository.Add(refund.Value);
            var recorded = await repository.SaveChangesAsync(cancellationToken);
            if (recorded.IsFailure) return recorded;
            remaining -= part;
        }

        foreach (var payment in pending)
        {
            if (remaining <= 0) break;
            var part = Math.Min(remaining, payment.Amount);
            payment.ReducePending(part); // nothing was received: just ask for less
            remaining -= part;
        }

        return await repository.SaveChangesAsync(cancellationToken);
    }

    public Task<bool> CanCoverDepositAsync(Guid customerId, decimal amount, string currency, CancellationToken cancellationToken = default) =>
        Task.FromResult(amount <= options.Value.MaxDepositAmount);

    public async Task<Result<DepositHold>> PreAuthorizeDepositAsync(DepositRequest request, CancellationToken cancellationToken = default)
    {
        var held = await families.For(request.Method).CreateDepositHandler().HoldAsync(request, cancellationToken);
        if (held.IsFailure) return held.Error;

        repository.Add(held.Value);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : new DepositHold(held.Value.Id, held.Value.Amount, held.Value.Currency);
    }

    public Task<Result> CaptureDepositAsync(Guid holdId, decimal amount, string reason, CancellationToken cancellationToken = default) =>
        WithDepositAsync(holdId, (handler, deposit) => handler.CaptureAsync(deposit, PaymentMoney.Round(amount), reason, cancellationToken), cancellationToken);

    public Task<Result> ReleaseDepositAsync(Guid holdId, CancellationToken cancellationToken = default) =>
        WithDepositAsync(holdId, (handler, deposit) => handler.ReleaseAsync(deposit, cancellationToken), cancellationToken);

    public async Task<decimal> GetUnconfirmedAmountAsync(Guid bookingId, PaymentMethod method, CancellationToken cancellationToken = default) =>
        (await repository.ListPaymentsForBookingAsync(bookingId, cancellationToken))
            .Where(p => p.Method == method && p.Status == PaymentStatus.Pending)
            .Sum(p => p.Amount);

    private async Task<Result> WithDepositAsync(Guid holdId, Func<IDepositHandler, Deposit, Task<Result>> action, CancellationToken cancellationToken)
    {
        var deposit = await repository.GetDepositAsync(holdId, cancellationToken);
        if (deposit is null) return PaymentErrors.NotFound("Deposit", holdId);

        var result = await action(families.For(deposit.Method).CreateDepositHandler(), deposit);
        return result.IsFailure ? result : await repository.SaveChangesAsync(cancellationToken);
    }
}
