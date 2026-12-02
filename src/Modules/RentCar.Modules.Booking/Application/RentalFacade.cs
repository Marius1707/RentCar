using System.Text.Json;
using Microsoft.Extensions.Logging;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Application;

public interface IRentalFacade
{
    /// <summary>Handover: cash received? → contract signed? → deposit pre-authorisation → pickup inspection → booking Active → vehicle Rented, contract Active.</summary>
    Task<Result<Booking>> StartRentalAsync(Guid bookingId, StartRentalRequest request, CancellationToken cancellationToken = default);

    /// <summary>Return: return inspection → extra fees → deposit capture / release → booking Completed → vehicle back to Fleet.</summary>
    Task<Result<Booking>> FinishRentalAsync(Guid bookingId, FinishRentalRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// FACADE pattern (spec §12, #8). One call for the operator; behind it, Contracts, Payments, Inspections,
/// the booking state machine and (through the booking's events) Fleet and Contracts. If a later step fails, the
/// earlier ones are compensated (deposit released).
/// </summary>
public sealed class RentalFacade(
    IBookingRepository repository,
    IRentalContractService contracts,
    IPaymentService payments,
    IInspectionService inspections,
    BookingPolicyProvider policies,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    ILogger<RentalFacade> logger) : IRentalFacade
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<Booking>> StartRentalAsync(Guid bookingId, StartRentalRequest request, CancellationToken cancellationToken = default)
    {
        var booking = await repository.GetAsync(bookingId, cancellationToken);
        if (booking is null) return BookingErrors.NotFound(bookingId);

        var allowed = booking.CanPerform(BookingAction.Start);
        if (allowed.IsFailure) return allowed.Error;

        // 1. Cash at the counter must have been received (confirmed by an operator in Payments)
        if (booking.PaymentMethod == PaymentMethod.Cash)
        {
            var unconfirmed = await payments.GetUnconfirmedAmountAsync(booking.Id, PaymentMethod.Cash, cancellationToken);
            if (unconfirmed > 0) return BookingErrors.CashPaymentNotConfirmed(unconfirmed, booking.Currency);
        }

        // 2. Contract: generated at confirmation, signed by the client (OTP + drawn signature), addenda signed too.
        //    It becomes Active in Contracts through the RentalStarted event.
        var contract = await contracts.GetForBookingAsync(booking.Id, cancellationToken);
        if (contract is null) return BookingErrors.ContractMissing;
        if (!contract.IsReadyForHandover) return BookingErrors.ContractNotSigned(contract.Number, contract.Status, contract.HasUnsignedAddenda);

        // 3. Deposit
        var hold = await payments.PreAuthorizeDepositAsync(new DepositRequest(
            booking.Id, booking.PartnerId, booking.CustomerId, booking.DepositAmount, booking.Currency,
            request.DepositMethod ?? booking.PaymentMethod ?? PaymentMethod.Card, request.CardToken), cancellationToken);
        if (hold.IsFailure) return hold.Error;

        // 4. Pickup inspection
        var inspection = await inspections.PerformPickupInspectionAsync(
            booking.Id, booking.VehicleId, new VehicleCondition(request.Mileage, request.FuelLevelPercent, IsClean: true, request.Notes), cancellationToken);
        if (inspection.IsFailure)
        {
            await CompensateStartAsync(hold.Value.HoldId, cancellationToken);
            return inspection.Error;
        }

        // 5. Booking Active (its event moves the vehicle to Rented in Fleet and the contract to Active in Contracts)
        var started = booking.Start(new RentalContractInfo(contract.ContractId, contract.Number), hold.Value.HoldId, inspection.Value, UtcNow);
        if (started.IsFailure)
        {
            await CompensateStartAsync(hold.Value.HoldId, cancellationToken);
            return started.Error;
        }

        Audit(booking, "StartRental", request, started);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            await CompensateStartAsync(hold.Value.HoldId, cancellationToken);
            return saved.Error;
        }

        return booking;
    }

    public async Task<Result<Booking>> FinishRentalAsync(Guid bookingId, FinishRentalRequest request, CancellationToken cancellationToken = default)
    {
        var booking = await repository.GetAsync(bookingId, cancellationToken);
        if (booking is null) return BookingErrors.NotFound(bookingId);

        var allowed = booking.CanPerform(BookingAction.Complete);
        if (allowed.IsFailure) return allowed.Error;

        var now = UtcNow;

        // 1. Return inspection (compared with the pickup one)
        var inspection = await inspections.PerformReturnInspectionAsync(
            booking.Id, booking.VehicleId, booking.PickupInspectionId ?? Guid.Empty,
            new VehicleCondition(request.Mileage, request.FuelLevelPercent, request.IsClean, request.Notes), cancellationToken);
        if (inspection.IsFailure) return inspection.Error;

        // 2. Extra fees. Lateness counts until the car was back (the return inspection), not until the damage cases were decided.
        var policy = await policies.GetAsync(booking.PartnerId, cancellationToken);
        var returnedAt = inspection.Value.CompletedAt is { } inspectedAt && inspectedAt < now ? inspectedAt : now;
        var fees = ReturnFeeCalculator.Calculate(booking, policy, inspection.Value, request.TrafficFines, returnedAt);
        var totalFees = fees.Sum(f => f.Amount);

        // 3. Deposit: fees are taken from it first, the rest is charged, then whatever is left is released
        if (booking.DepositHoldId is { } holdId)
        {
            var fromDeposit = Math.Min(totalFees, booking.DepositAmount);
            if (fromDeposit > 0)
            {
                var captured = await payments.CaptureDepositAsync(holdId, fromDeposit, "Fees after return", cancellationToken);
                if (captured.IsFailure) return captured.Error;
            }

            var rest = totalFees - fromDeposit;
            if (rest > 0)
            {
                var charged = await payments.ChargeAsync(new ChargeRequest(
                    booking.Id, booking.PartnerId, booking.CustomerId, rest, booking.Currency, booking.PaymentMethod ?? PaymentMethod.Card, "Fees after return exceeding the deposit"), cancellationToken);
                if (charged.IsFailure) return charged.Error;
            }

            var released = await payments.ReleaseDepositAsync(holdId, cancellationToken);
            if (released.IsFailure) logger.LogWarning("Deposit hold {HoldId} of booking {BookingId} not released: {Error}", holdId, booking.Id, released.Error.Message);
        }

        // 4. Booking Completed (its event returns the vehicle in Fleet)
        var completed = booking.Complete(inspection.Value, fees, now);
        if (completed.IsFailure) return completed.Error;

        Audit(booking, "FinishRental", request, completed);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : booking;
    }

    private async Task CompensateStartAsync(Guid holdId, CancellationToken cancellationToken)
    {
        var released = await payments.ReleaseDepositAsync(holdId, cancellationToken);
        if (released.IsFailure) logger.LogWarning("Deposit hold {HoldId} not released after a failed handover: {Error}", holdId, released.Error.Message);
    }

    private void Audit<T>(Booking booking, string action, T parameters, Result result) =>
        repository.AddAudit(BookingAuditEntry.Create(
            booking, action, AuditEntryKind.Execute, JsonSerializer.Serialize(parameters, Json), undoState: null, supportsUndo: false,
            currentUser.UserId, currentUser.Role?.ToString(), UtcNow, result));
}
