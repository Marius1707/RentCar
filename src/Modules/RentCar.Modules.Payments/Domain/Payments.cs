using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Payments.Domain;

public enum PaymentStatus
{
    /// <summary>Accepted, money expected (cash at the counter, bank transfer).</summary>
    Pending,
    Completed,
    Failed,
    Cancelled,
    PartiallyRefunded,
    Refunded
}

public enum DepositStatus
{
    Held,
    PartiallyCaptured,
    Captured,
    Released
}

public enum RefundStatus
{
    /// <summary>To be paid out (cash at the counter, bank transfer); an operator confirms.</summary>
    Pending,
    Completed,
    Failed
}

public static class PaymentMoney
{
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

/// <summary>A payment for a booking (spec §4): amount, MDL, method, status, external (gateway) reference.</summary>
public sealed class Payment : AggregateRoot
{
    private Payment()
    {
        // EF Core
    }

    public Guid BookingId { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid CustomerId { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = "MDL";

    public PaymentMethod Method { get; private set; }

    public PaymentStatus Status { get; private set; }

    public string Description { get; private set; } = null!;

    /// <summary>Gateway transaction id, cash receipt or transfer reference.</summary>
    public string? ExternalReference { get; private set; }

    public string? Gateway { get; private set; }

    /// <summary>Reusable card token returned by the gateway (never the card number).</summary>
    public string? CardToken { get; private set; }

    public string? FailureCode { get; private set; }

    public string? FailureMessage { get; private set; }

    public decimal RefundedAmount { get; private set; }

    public DateTime? CompletedAt { get; private set; }

    public Guid? ConfirmedBy { get; private set; }

    public decimal Refundable => Status is PaymentStatus.Completed or PaymentStatus.PartiallyRefunded ? Amount - RefundedAmount : 0m;

    public static Payment Create(ChargeRequest request) => new()
    {
        BookingId = request.BookingId,
        PartnerId = request.PartnerId,
        CustomerId = request.CustomerId,
        Amount = PaymentMoney.Round(request.Amount),
        Currency = request.Currency,
        Method = request.Method,
        Description = request.Description,
        Status = PaymentStatus.Pending
    };

    public void MarkCompleted(string externalReference, string? gateway, string? cardToken, DateTime utcNow)
    {
        Status = PaymentStatus.Completed;
        ExternalReference = externalReference;
        Gateway = gateway;
        CardToken = cardToken;
        CompletedAt = utcNow;
        RaiseSettled(utcNow);
    }

    /// <summary>Erasure of the client: the reusable card token is personal data no law obliges us to keep.</summary>
    public bool ForgetCardToken()
    {
        if (CardToken is null) return false;
        CardToken = null;
        return true;
    }

    public void MarkPending(string reference) => ExternalReference = reference;

    public void MarkFailed(string code, string message, string? gateway)
    {
        Status = PaymentStatus.Failed;
        FailureCode = code;
        FailureMessage = message;
        Gateway = gateway;
    }

    /// <summary>Operator confirms that the cash / transfer was received.</summary>
    public Result Confirm(Guid operatorId, DateTime utcNow)
    {
        if (Status != PaymentStatus.Pending)
        {
            return PaymentErrors.NotPending("Payment", Status.ToString());
        }

        Status = PaymentStatus.Completed;
        ConfirmedBy = operatorId;
        CompletedAt = utcNow;
        RaiseSettled(utcNow);
        return Result.Success();
    }

    /// <summary>Reporting (cash received): through the outbox.</summary>
    private void RaiseSettled(DateTime utcNow) =>
        Raise(new PaymentSettledIntegrationEvent(Id, BookingId, PartnerId, CustomerId, Amount, Currency, Method.ToString(), utcNow));

    /// <summary>Reduces a payment that was never received (pending); fully reduced → cancelled.</summary>
    public void ReducePending(decimal amount)
    {
        Amount = PaymentMoney.Round(Amount - amount);
        if (Amount <= 0)
        {
            Amount = 0;
            Status = PaymentStatus.Cancelled;
        }
    }

    public void RegisterRefund(decimal amount)
    {
        RefundedAmount = PaymentMoney.Round(RefundedAmount + amount);
        Status = RefundedAmount >= Amount ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
    }
}

/// <summary>Deposit pre-authorisation: Held → (partially) Captured → Released.</summary>
public sealed class Deposit : AggregateRoot
{
    private Deposit()
    {
        // EF Core
    }

    public Guid BookingId { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid CustomerId { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = "MDL";

    public PaymentMethod Method { get; private set; }

    public DepositStatus Status { get; private set; }

    public decimal CapturedAmount { get; private set; }

    public decimal Remaining => Amount - CapturedAmount;

    /// <summary>Gateway authorisation id, cash receipt or framework contract.</summary>
    public string ExternalReference { get; private set; } = null!;

    public string? Gateway { get; private set; }

    /// <summary>Card deposits: the gateway already released the rest when capturing.</summary>
    public bool IsSettledByGateway { get; private set; }

    public Guid? ConfirmedBy { get; private set; }

    public DateTime HeldAt { get; private set; }

    public DateTime? ReleasedAt { get; private set; }

    public static Deposit Hold(DepositRequest request, string externalReference, string? gateway, Guid? confirmedBy, DateTime utcNow) => new()
    {
        BookingId = request.BookingId,
        PartnerId = request.PartnerId,
        CustomerId = request.CustomerId,
        Amount = PaymentMoney.Round(request.Amount),
        Currency = request.Currency,
        Method = request.Method,
        Status = DepositStatus.Held,
        ExternalReference = externalReference,
        Gateway = gateway,
        ConfirmedBy = confirmedBy,
        HeldAt = utcNow
    };

    /// <summary>Checks a capture before money moves.</summary>
    public Result CanCapture(decimal amount)
    {
        if (Status is DepositStatus.Released or DepositStatus.Captured || IsSettledByGateway)
        {
            return PaymentErrors.DepositClosed(Status);
        }

        return amount <= 0 || PaymentMoney.Round(amount) > Remaining
            ? PaymentErrors.CaptureExceedsDeposit(amount, Remaining)
            : Result.Success();
    }

    public Result Capture(decimal amount, bool settledByGateway = false)
    {
        var allowed = CanCapture(amount);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        CapturedAmount = PaymentMoney.Round(CapturedAmount + amount);
        Status = Remaining == 0 ? DepositStatus.Captured : DepositStatus.PartiallyCaptured;
        IsSettledByGateway = settledByGateway;
        return Result.Success();
    }

    /// <summary>Releases what is still blocked. Already released → no-op (idempotent).</summary>
    public Result Release(DateTime utcNow)
    {
        if (Status == DepositStatus.Released)
        {
            return Result.Success();
        }

        Status = DepositStatus.Released;
        ReleasedAt = utcNow;
        Raise(new DepositReleasedIntegrationEvent(Id, BookingId, PartnerId, CustomerId, Remaining, CapturedAmount, Currency, utcNow));
        return Result.Success();
    }
}

public sealed class Refund : AggregateRoot
{
    private Refund()
    {
        // EF Core
    }

    public Guid PaymentId { get; private set; }

    public Guid BookingId { get; private set; }

    public Guid PartnerId { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = "MDL";

    public PaymentMethod Method { get; private set; }

    public RefundStatus Status { get; private set; }

    public string Reason { get; private set; } = null!;

    public string? ExternalReference { get; private set; }

    public DateTime? CompletedAt { get; private set; }

    public Guid? ConfirmedBy { get; private set; }

    public static Refund For(Payment payment, decimal amount, string reason) => new()
    {
        PaymentId = payment.Id,
        BookingId = payment.BookingId,
        PartnerId = payment.PartnerId,
        Amount = PaymentMoney.Round(amount),
        Currency = payment.Currency,
        Method = payment.Method,
        Reason = reason,
        Status = RefundStatus.Pending
    };

    public void MarkCompleted(string externalReference, DateTime utcNow)
    {
        Status = RefundStatus.Completed;
        ExternalReference = externalReference;
        CompletedAt = utcNow;
        RaiseSettled(utcNow);
    }

    public void MarkPending(string reference) => ExternalReference = reference;

    /// <summary>Operator confirms the cash / transfer was paid out.</summary>
    public Result Confirm(Guid operatorId, DateTime utcNow)
    {
        if (Status != RefundStatus.Pending)
        {
            return PaymentErrors.NotPending("Refund", Status.ToString());
        }

        Status = RefundStatus.Completed;
        ConfirmedBy = operatorId;
        CompletedAt = utcNow;
        RaiseSettled(utcNow);
        return Result.Success();
    }

    /// <summary>Reporting (money given back): through the outbox.</summary>
    private void RaiseSettled(DateTime utcNow) =>
        Raise(new RefundSettledIntegrationEvent(Id, PaymentId, BookingId, PartnerId, Amount, Currency, Reason, utcNow));
}

public static class PaymentErrors
{
    public static Error NotFound(string what, Guid id) => Error.NotFound($"Payments.{what}.NotFound", $"{what} '{id}' was not found.");

    public static Error NotPending(string what, string status) => Error.Conflict($"Payments.{what}.NotPending", $"The {what.ToLowerInvariant()} is {status}, not pending.");

    public static Error CardTokenRequired => Error.Validation("Payments.CardTokenRequired", "A card is required (no card was used for this booking yet).");

    public static Error Gateway(string code, string message) => Error.Conflict($"Payments.Gateway.{code}", message);

    public static Error BankTransferB2BOnly => Error.Forbidden("Payments.BankTransferB2BOnly", "Bank transfer is available only to corporate (B2B) clients with a valid framework contract.");

    public static Error CashNeedsOperator => Error.Forbidden("Payments.CashNeedsOperator", "A cash deposit must be received and confirmed by an operator at the counter.");

    public static Error DepositClosed(DepositStatus status) => Error.Conflict("Payments.Deposit.Closed", $"The deposit is {status}.");

    public static Error CaptureExceedsDeposit(decimal amount, decimal remaining) =>
        Error.Validation("Payments.Deposit.CaptureExceedsDeposit", $"Cannot capture {amount:0.00}: {remaining:0.00} is still blocked.");

    public static Error RefundExceedsPaid(decimal amount, decimal refundable) =>
        Error.Conflict("Payments.RefundExceedsPaid", $"Cannot refund {amount:0.00}: only {refundable:0.00} can be refunded.");

    public static Error Forbidden => Error.Forbidden("Payments.Forbidden", "You are not allowed to perform this operation.");
}
