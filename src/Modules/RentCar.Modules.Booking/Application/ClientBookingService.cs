using System.Text.Json;
using FluentValidation;
using Microsoft.Extensions.Logging;
using RentCar.Modules.Bookings.Application.Commands;
using RentCar.Modules.Bookings.Application.Validation;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Bookings.Application;

/// <summary>Search, booking and self-service for clients.</summary>
public interface IClientBookingService
{
    Task<Result<IReadOnlyList<AvailableVehicleDto>>> SearchAvailableAsync(AvailabilityQuery query, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> CreateAsync(CreateBookingRequest request, CancellationToken cancellationToken = default);

    /// <summary>Pays a held booking: card (online), cash (at the counter, confirmed later) or bank transfer (B2B).</summary>
    Task<Result<BookingDto>> PayAsync(Guid bookingId, PayBookingRequest request, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> CancelAsync(Guid bookingId, ReasonRequest request, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<BookingSummaryDto>>> ListMineAsync(CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> GetMineAsync(Guid bookingId, CancellationToken cancellationToken = default);

    /// <summary>"Book the same again": clones a previous booking of the client for a new interval.</summary>
    Task<Result<BookingDto>> RebookAsync(Guid bookingId, RebookRequest request, CancellationToken cancellationToken = default);

    /// <summary>Penalty and refund if the client cancelled now (nothing is changed).</summary>
    Task<Result<CancellationPreviewDto>> PreviewCancellationAsync(Guid bookingId, CancellationToken cancellationToken = default);

    /// <summary>Extends the client's active rental (same command as the operator's: free vehicle, priced and charged).</summary>
    Task<Result<BookingDto>> ExtendAsync(Guid bookingId, ExtendBookingRequest request, CancellationToken cancellationToken = default);
}

internal sealed class ClientBookingService(
    IBookingRepository repository,
    AvailabilityService availability,
    BookingPolicyProvider policies,
    IBookingValidator validator,
    IBookingCommandInvoker invoker,
    BookingCommandFactory commands,
    IFleetDirectory fleet,
    IPartnerDirectory partners,
    ICustomerDirectory customers,
    IPriceQuoteProvider pricing,
    IPaymentService payments,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IValidator<AvailabilityQuery> availabilityValidator,
    IValidator<CreateBookingRequest> createValidator,
    IValidator<RebookRequest> rebookValidator,
    IValidator<ReasonRequest> reasonValidator,
    IValidator<ExtendBookingRequest> extendValidator,
    ILogger<ClientBookingService> logger) : IClientBookingService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<AvailableVehicleDto>>> SearchAvailableAsync(AvailabilityQuery query, CancellationToken cancellationToken = default)
    {
        if (await availabilityValidator.ValidateToErrorAsync(query, cancellationToken) is { } error) return error;

        var free = await availability.FindFreeVehiclesAsync(new FleetVehicleSearch
        {
            LocationId = query.LocationId,
            PartnerId = query.PartnerId,
            Class = query.Class,
            FuelType = query.FuelType,
            Transmission = query.Transmission,
            MinSeats = query.MinSeats,
            Features = query.Features
        }, query.PickupAt, query.ReturnAt, cancellationToken);

        var results = new List<AvailableVehicleDto>();
        var partnerNames = new Dictionary<Guid, string>();
        var locations = new Dictionary<Guid, LocationInfo?>();
        foreach (var vehicle in free)
        {
            var quote = await pricing.QuoteAsync(new PriceQuoteQuery(vehicle.PartnerId, vehicle.VehicleId, query.PickupAt, query.ReturnAt, [], null, null), cancellationToken);
            if (quote.IsFailure) continue; // no tariff → not bookable
            if (query.MaxTotalPrice is { } max && quote.Value.Total > max) continue;

            partnerNames.TryGetValue(vehicle.PartnerId, out var partnerName);
            if (partnerName is null)
            {
                partnerName = (await partners.GetPartnerAsync(vehicle.PartnerId, cancellationToken))?.Name ?? "";
                partnerNames[vehicle.PartnerId] = partnerName;
            }

            if (!locations.TryGetValue(vehicle.LocationId, out var location))
            {
                location = await partners.GetLocationAsync(vehicle.LocationId, cancellationToken);
                locations[vehicle.LocationId] = location;
            }

            results.Add(new AvailableVehicleDto(vehicle.VehicleId, vehicle.PartnerId, vehicle.LocationId, vehicle.Make, vehicle.Model, vehicle.Class,
                vehicle.FuelType, vehicle.Transmission, vehicle.Seats, vehicle.Features ?? [], quote.Value.Total, quote.Value.Deposit, quote.Value.Currency,
                vehicle.Year, vehicle.Color, vehicle.Photos ?? [], partnerName, location?.Name, location?.City));
        }

        return Result.Success<IReadOnlyList<AvailableVehicleDto>>(results.OrderBy(r => r.TotalPrice).ToList());
    }

    public async Task<Result<BookingDto>> CreateAsync(CreateBookingRequest request, CancellationToken cancellationToken = default)
    {
        if (await createValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;
        if (currentUser.Role != UserRole.Client || currentUser.UserId is not { } customerId) return BookingErrors.CustomerNotFound;

        var vehicle = await fleet.GetVehicleAsync(request.VehicleId, cancellationToken);
        if (vehicle is null) return BookingErrors.VehicleNotFound(request.VehicleId);

        var returnLocationId = request.ReturnLocationId ?? vehicle.LocationId;
        if (returnLocationId != vehicle.LocationId &&
            !await partners.LocationBelongsToPartnerAsync(vehicle.PartnerId, returnLocationId, cancellationToken))
        {
            return BookingErrors.LocationNotOfPartner(returnLocationId);
        }

        var draft = Booking.CreateDraft(
            customerId, vehicle.PartnerId, vehicle.VehicleId, vehicle.Class, vehicle.LocationId, returnLocationId,
            request.PickupAt, request.ReturnAt,
            (request.Extras ?? []).Select(e => new BookingExtra(e.Type, e.Quantity)),
            request.PromoCode);

        return await PlaceAsync(draft, vehicle, "CreateBooking", request, cancellationToken);
    }

    public async Task<Result<BookingDto>> RebookAsync(Guid bookingId, RebookRequest request, CancellationToken cancellationToken = default)
    {
        if (await rebookValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;

        var source = await GetOwnAsync(bookingId, cancellationToken);
        if (source.IsFailure) return source.Error;

        var vehicle = await fleet.GetVehicleAsync(source.Value.VehicleId, cancellationToken);
        if (vehicle is null) return BookingErrors.VehicleNotFound(source.Value.VehicleId);

        var draft = source.Value.CloneForRebooking(request.PickupAt, request.ReturnAt);
        return await PlaceAsync(draft, vehicle, "Rebook", new { SourceBookingId = bookingId, request.PickupAt, request.ReturnAt }, cancellationToken);
    }

    public async Task<Result<BookingDto>> PayAsync(Guid bookingId, PayBookingRequest request, CancellationToken cancellationToken = default)
    {
        var own = await GetOwnAsync(bookingId, cancellationToken);
        if (own.IsFailure) return own.Error;
        var booking = own.Value;

        if (booking.IsHoldExpired(UtcNow))
        {
            booking.Expire(UtcNow);
            await repository.SaveChangesAsync(cancellationToken);
            return BookingErrors.HoldExpired;
        }

        var allowed = booking.CanPerform(BookingAction.Pay);
        if (allowed.IsFailure) return allowed.Error;

        var receipt = await payments.ChargeAsync(new ChargeRequest(
            booking.Id, booking.PartnerId, booking.CustomerId, booking.TotalPrice, booking.Currency, request.Method, "Rental payment", request.CardToken), cancellationToken);
        if (receipt.IsFailure) return receipt.Error;

        var paid = booking.MarkPaid(receipt.Value.PaymentId, receipt.Value.Amount, request.Method, UtcNow);
        if (paid.IsFailure)
        {
            await payments.RefundAsync(booking.Id, receipt.Value.Amount, booking.Currency, "Payment could not be applied", cancellationToken);
            return paid.Error;
        }

        if (booking.PromoCode is { } promo)
        {
            // The price was accepted at hold time; a late failure is logged, not charged to the client.
            var used = await pricing.RegisterPromoCodeUseAsync(booking.PartnerId, promo, cancellationToken);
            if (used.IsFailure) logger.LogWarning("Promo code {Code} use not registered for booking {BookingId}: {Error}", promo, booking.Id, used.Error.Message);
        }

        Audit(booking, "PayBooking", new { receipt.Value.PaymentId, receipt.Value.Amount }, paid);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : booking.ToDto();
    }

    public async Task<Result<BookingDto>> CancelAsync(Guid bookingId, ReasonRequest request, CancellationToken cancellationToken = default)
    {
        if (await reasonValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;

        var own = await GetOwnAsync(bookingId, cancellationToken);
        if (own.IsFailure) return own.Error;

        var cancelled = await invoker.ExecuteAsync(commands.Cancel(bookingId, request), cancellationToken);
        return cancelled.IsFailure ? cancelled.Error : cancelled.Value.ToDto();
    }

    public async Task<Result<CancellationPreviewDto>> PreviewCancellationAsync(Guid bookingId, CancellationToken cancellationToken = default)
    {
        var own = await GetOwnAsync(bookingId, cancellationToken);
        if (own.IsFailure) return own.Error;
        var booking = own.Value;

        var policy = await policies.GetAsync(booking.PartnerId, cancellationToken);
        var now = UtcNow;
        var (penalty, refund) = Commands.CancelBookingCommand.CancellationCharges(booking, policy, now);
        var timeLeft = booking.PickupAt - now;

        return new CancellationPreviewDto(
            booking.CanPerform(BookingAction.Cancel).IsSuccess,
            booking.NetPaid,
            booking.NetPaid > 0 ? policy.CancellationPenaltyPercent(timeLeft) : 0m,
            penalty,
            refund,
            booking.Currency,
            booking.PickupAt,
            Math.Round(timeLeft.TotalHours, 1),
            policy.CancellationTiers.Select(t => new CancellationTierDto(t.MinHoursBeforePickup, t.PenaltyPercent)).ToList());
    }

    public async Task<Result<BookingDto>> ExtendAsync(Guid bookingId, ExtendBookingRequest request, CancellationToken cancellationToken = default)
    {
        if (await extendValidator.ValidateToErrorAsync(request, cancellationToken) is { } error) return error;

        var own = await GetOwnAsync(bookingId, cancellationToken);
        if (own.IsFailure) return own.Error;

        // COMMAND: the same ExtendBookingCommand as the operator's, audited with the client as actor.
        var extended = await invoker.ExecuteAsync(commands.Extend(bookingId, request), cancellationToken);
        return extended.IsFailure ? extended.Error : extended.Value.ToDto();
    }

    public async Task<Result<IReadOnlyList<BookingSummaryDto>>> ListMineAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } customerId) return BookingErrors.CustomerNotFound;

        var bookings = await repository.ListByCustomerAsync(customerId, cancellationToken);
        return Result.Success<IReadOnlyList<BookingSummaryDto>>(bookings.Select(b => b.ToSummary()).ToList());
    }

    public async Task<Result<BookingDto>> GetMineAsync(Guid bookingId, CancellationToken cancellationToken = default)
    {
        var own = await GetOwnAsync(bookingId, cancellationToken);
        return own.IsFailure ? own.Error : own.Value.ToDto();
    }

    /// <summary>Prices the draft, runs the validation chain, holds the vehicle for 15 minutes and stores it.</summary>
    private async Task<Result<BookingDto>> PlaceAsync<T>(Booking draft, FleetVehicleInfo vehicle, string action, T auditParameters, CancellationToken cancellationToken)
    {
        var customer = await customers.GetCustomerAsync(draft.CustomerId, cancellationToken);
        if (customer is null) return BookingErrors.CustomerNotFound;

        var policy = await policies.GetAsync(draft.PartnerId, cancellationToken);

        var extras = draft.Extras.Select(e => new RentalExtraSelection(e.Type, e.Quantity)).ToList();
        if (draft.IsOneWay)
        {
            extras.Add(new RentalExtraSelection(ExtraType.OneWayDropOff));
        }

        var quote = await pricing.QuoteAsync(new PriceQuoteQuery(
            draft.PartnerId, draft.VehicleId, draft.PickupAt, draft.ReturnAt, extras, draft.PromoCode,
            customer.DateOfBirth, customer.LoyaltyTier, customer.IsCorporate), cancellationToken);
        if (quote.IsFailure) return quote.Error;

        draft.ApplyQuote(quote.Value.Currency, quote.Value.Total, quote.Value.Deposit,
            quote.Value.Lines.Select(l => new BookingPriceLine(l.Kind, l.Description, l.Amount, l.Code)));

        // CHAIN OF RESPONSIBILITY: availability → RCA/ITP → age/licence → blacklist → documents → deposit
        var valid = await validator.ValidateAsync(
            new BookingValidationContext(customer, vehicle, draft.PickupAt, draft.ReturnAt, policy, draft.DepositAmount, draft.Currency),
            cancellationToken);
        if (valid.IsFailure) return valid.Error;

        var held = draft.Hold(UtcNow, policy.HoldMinutes, policy.BufferMinutes);
        if (held.IsFailure) return held.Error;

        repository.Add(draft);
        Audit(draft, action, auditParameters, held);

        // The exclusion constraint is the final guard against a concurrent booking of the same vehicle.
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : draft.ToDto();
    }

    private async Task<Result<Booking>> GetOwnAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var booking = await repository.GetAsync(bookingId, cancellationToken);
        return booking is null || booking.CustomerId != currentUser.UserId
            ? BookingErrors.NotFound(bookingId)
            : booking;
    }

    private void Audit<T>(Booking booking, string action, T parameters, Result result) =>
        repository.AddAudit(BookingAuditEntry.Create(
            booking, action, AuditEntryKind.Execute, JsonSerializer.Serialize(parameters, Json), null, false,
            currentUser.UserId, currentUser.Role?.ToString(), UtcNow, result));
}
