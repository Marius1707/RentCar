using RentCar.Modules.Payments.Application.Gateways;
using RentCar.Modules.Payments.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Payments.Application.Methods;

// ============================================================================================
// ABSTRACT FACTORY (spec §12, #2). A payment method is a FAMILY of three products that must
// work together: how money is taken, how the deposit is blocked, how money is given back.
// Mixing families (e.g. a card refund for a cash payment) is impossible by construction.
// ============================================================================================

public interface IPaymentProcessor
{
    /// <summary>Returns the payment (Completed, Pending or Failed) — the caller stores it.</summary>
    Task<Result<Payment>> ProcessAsync(ChargeRequest request, CancellationToken cancellationToken = default);
}

public interface IDepositHandler
{
    Task<Result<Deposit>> HoldAsync(DepositRequest request, CancellationToken cancellationToken = default);

    Task<Result> CaptureAsync(Deposit deposit, decimal amount, string reason, CancellationToken cancellationToken = default);

    Task<Result> ReleaseAsync(Deposit deposit, CancellationToken cancellationToken = default);
}

public interface IRefundHandler
{
    /// <summary>Refunds (part of) a completed payment. Card: through the gateway; cash/transfer: pending until paid out.</summary>
    Task<Result<Refund>> RefundAsync(Payment payment, decimal amount, string reason, CancellationToken cancellationToken = default);
}

public interface IPaymentMethodFactory
{
    PaymentMethod Method { get; }

    IPaymentProcessor CreateProcessor();

    IDepositHandler CreateDepositHandler();

    IRefundHandler CreateRefundHandler();
}

/// <summary>Picks the factory (family) for a payment method. All factories come from DI.</summary>
public sealed class PaymentMethodFactoryProvider(IEnumerable<IPaymentMethodFactory> factories)
{
    public IPaymentMethodFactory For(PaymentMethod method) =>
        factories.FirstOrDefault(f => f.Method == method)
        ?? throw new InvalidOperationException($"No payment family registered for {method}.");
}

// ---------------------------------------- Card ----------------------------------------

/// <summary>Card family: everything goes through the configured gateway (Adapter).</summary>
public sealed class CardPaymentFactory(IPaymentGateway gateway, IPaymentsRepository repository, IClock clock) : IPaymentMethodFactory
{
    public PaymentMethod Method => PaymentMethod.Card;

    public IPaymentProcessor CreateProcessor() => new CardPaymentProcessor(gateway, repository, clock);

    public IDepositHandler CreateDepositHandler() => new CardDepositHandler(gateway, clock);

    public IRefundHandler CreateRefundHandler() => new CardRefundHandler(gateway, clock);
}

internal sealed class CardPaymentProcessor(IPaymentGateway gateway, IPaymentsRepository repository, IClock clock) : IPaymentProcessor
{
    public async Task<Result<Payment>> ProcessAsync(ChargeRequest request, CancellationToken cancellationToken = default)
    {
        var cardToken = request.CardToken ?? await repository.GetCardTokenForBookingAsync(request.BookingId, cancellationToken);
        if (cardToken is null)
        {
            return PaymentErrors.CardTokenRequired;
        }

        var payment = Payment.Create(request);
        var response = await gateway.ChargeAsync(
            new GatewayPaymentRequest(request.Amount, request.Currency, cardToken, request.BookingId.ToString("N"), request.Description), cancellationToken);

        if (response.Success)
        {
            payment.MarkCompleted(response.TransactionId!, gateway.Name, response.CardToken ?? cardToken, clock.UtcNow);
        }
        else
        {
            payment.MarkFailed(response.Error.ToString(), response.Message ?? "Payment refused.", gateway.Name);
        }

        return payment;
    }
}

internal sealed class CardDepositHandler(IPaymentGateway gateway, IClock clock) : IDepositHandler
{
    public async Task<Result<Deposit>> HoldAsync(DepositRequest request, CancellationToken cancellationToken = default)
    {
        if (request.CardToken is null)
        {
            return PaymentErrors.CardTokenRequired;
        }

        var response = await gateway.AuthorizeAsync(
            new GatewayPaymentRequest(request.Amount, request.Currency, request.CardToken, request.BookingId.ToString("N"), "Deposit"), cancellationToken);

        return response.Success
            ? Deposit.Hold(request, response.TransactionId!, gateway.Name, confirmedBy: null, clock.UtcNow)
            : PaymentErrors.Gateway(response.Error.ToString(), response.Message ?? "Pre-authorisation refused.");
    }

    public async Task<Result> CaptureAsync(Deposit deposit, decimal amount, string reason, CancellationToken cancellationToken = default)
    {
        var allowed = deposit.CanCapture(amount);
        if (allowed.IsFailure) return allowed;

        // A card authorisation is captured once; the gateway releases what is left.
        var response = await gateway.CaptureAsync(deposit.ExternalReference, amount, deposit.Currency, cancellationToken);
        return response.Success
            ? deposit.Capture(amount, settledByGateway: true)
            : PaymentErrors.Gateway(response.Error.ToString(), response.Message ?? "Capture refused.");
    }

    public async Task<Result> ReleaseAsync(Deposit deposit, CancellationToken cancellationToken = default)
    {
        if (deposit.Status != DepositStatus.Released && !deposit.IsSettledByGateway)
        {
            var response = await gateway.VoidAsync(deposit.ExternalReference, cancellationToken);
            if (!response.Success) return PaymentErrors.Gateway(response.Error.ToString(), response.Message ?? "Release refused.");
        }

        return deposit.Release(clock.UtcNow);
    }
}

internal sealed class CardRefundHandler(IPaymentGateway gateway, IClock clock) : IRefundHandler
{
    public async Task<Result<Refund>> RefundAsync(Payment payment, decimal amount, string reason, CancellationToken cancellationToken = default)
    {
        var response = await gateway.RefundAsync(payment.ExternalReference!, amount, payment.Currency, cancellationToken);
        if (!response.Success)
        {
            return PaymentErrors.Gateway(response.Error.ToString(), response.Message ?? "Refund refused.");
        }

        var refund = Refund.For(payment, amount, reason);
        refund.MarkCompleted(response.TransactionId!, clock.UtcNow);
        payment.RegisterRefund(amount);
        return refund;
    }
}

// ---------------------------------------- Cash ----------------------------------------

/// <summary>Cash family: paid at the counter (pending until an operator confirms); the deposit is cash taken by an operator.</summary>
public sealed class CashPaymentFactory(ICurrentUser currentUser, IClock clock) : IPaymentMethodFactory
{
    public PaymentMethod Method => PaymentMethod.Cash;

    public IPaymentProcessor CreateProcessor() => new CashPaymentProcessor();

    public IDepositHandler CreateDepositHandler() => new CashDepositHandler(currentUser, clock);

    public IRefundHandler CreateRefundHandler() => new CounterRefundHandler("CASH-OUT");
}

internal sealed class CashPaymentProcessor : IPaymentProcessor
{
    public Task<Result<Payment>> ProcessAsync(ChargeRequest request, CancellationToken cancellationToken = default)
    {
        var payment = Payment.Create(request);
        payment.MarkPending($"CASH-{Reference(request.BookingId)}");
        return Task.FromResult(Result.Success(payment));
    }

    internal static string Reference(Guid id) => id.ToString("N")[..8].ToUpperInvariant();
}

internal sealed class CashDepositHandler(ICurrentUser currentUser, IClock clock) : IDepositHandler
{
    public Task<Result<Deposit>> HoldAsync(DepositRequest request, CancellationToken cancellationToken = default)
    {
        // The banknotes are counted by the operator who performs the handover: that is the confirmation.
        if (!currentUser.IsInRole(UserRole.Operator, UserRole.Admin) || currentUser.UserId is not { } operatorId)
        {
            return Task.FromResult<Result<Deposit>>(PaymentErrors.CashNeedsOperator);
        }

        return Task.FromResult<Result<Deposit>>(Deposit.Hold(request, $"CASH-DEP-{CashPaymentProcessor.Reference(request.BookingId)}", null, operatorId, clock.UtcNow));
    }

    public Task<Result> CaptureAsync(Deposit deposit, decimal amount, string reason, CancellationToken cancellationToken = default) =>
        Task.FromResult(deposit.Capture(amount)); // the operator keeps that part of the cash

    public Task<Result> ReleaseAsync(Deposit deposit, CancellationToken cancellationToken = default) =>
        Task.FromResult(deposit.Release(clock.UtcNow)); // the rest is handed back at the counter
}

/// <summary>Cash and transfer refunds are paid out by people: pending until an operator confirms.</summary>
internal sealed class CounterRefundHandler(string referencePrefix) : IRefundHandler
{
    public Task<Result<Refund>> RefundAsync(Payment payment, decimal amount, string reason, CancellationToken cancellationToken = default)
    {
        var refund = Refund.For(payment, amount, reason);
        refund.MarkPending($"{referencePrefix}-{CashPaymentProcessor.Reference(payment.BookingId)}");
        payment.RegisterRefund(amount);
        return Task.FromResult(Result.Success(refund));
    }
}

// ------------------------------------ Bank transfer ------------------------------------

/// <summary>
/// Bank-transfer family (B2B): only for corporate clients; the payment stays Pending until an operator
/// confirms the transfer; the deposit is covered by the framework contract (no money is blocked).
/// </summary>
public sealed class BankTransferPaymentFactory(ICustomerDirectory customers, IClock clock) : IPaymentMethodFactory
{
    public PaymentMethod Method => PaymentMethod.BankTransfer;

    public IPaymentProcessor CreateProcessor() => new BankTransferPaymentProcessor(customers, clock);

    public IDepositHandler CreateDepositHandler() => new FrameworkContractDepositHandler(customers, clock);

    public IRefundHandler CreateRefundHandler() => new CounterRefundHandler("TRF-OUT");
}

internal sealed class BankTransferPaymentProcessor(ICustomerDirectory customers, IClock clock) : IPaymentProcessor
{
    public async Task<Result<Payment>> ProcessAsync(ChargeRequest request, CancellationToken cancellationToken = default)
    {
        var customer = await customers.GetCustomerAsync(request.CustomerId, cancellationToken);
        if (customer is not { IsCorporate: true })
        {
            return PaymentErrors.BankTransferB2BOnly;
        }

        var payment = Payment.Create(request);
        payment.MarkPending($"TRF-{clock.Today:yyyyMM}-{CashPaymentProcessor.Reference(request.BookingId)}");
        return payment;
    }
}

internal sealed class FrameworkContractDepositHandler(ICustomerDirectory customers, IClock clock) : IDepositHandler
{
    public async Task<Result<Deposit>> HoldAsync(DepositRequest request, CancellationToken cancellationToken = default)
    {
        var customer = await customers.GetCustomerAsync(request.CustomerId, cancellationToken);
        if (customer is not { IsCorporate: true, CorporateAccountId: { } accountId })
        {
            return PaymentErrors.BankTransferB2BOnly;
        }

        var account = await customers.GetCorporateAccountAsync(accountId, cancellationToken);
        return Deposit.Hold(request, $"FRAMEWORK-{account?.FrameworkContractNumber ?? accountId.ToString("N")[..8]}", null, null, clock.UtcNow);
    }

    public Task<Result> CaptureAsync(Deposit deposit, decimal amount, string reason, CancellationToken cancellationToken = default) =>
        Task.FromResult(deposit.Capture(amount)); // billed on the monthly invoice

    public Task<Result> ReleaseAsync(Deposit deposit, CancellationToken cancellationToken = default) =>
        Task.FromResult(deposit.Release(clock.UtcNow));
}
