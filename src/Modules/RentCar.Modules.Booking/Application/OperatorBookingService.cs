using FluentValidation;
using RentCar.Modules.Bookings.Application.Commands;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Validation;

namespace RentCar.Modules.Bookings.Application;

/// <summary>Operator back-office. Controllers get it through <see cref="TenantBookingOperatorServiceProxy"/>.</summary>
public interface IBookingOperatorService
{
    /// <summary>The audit journal of every booking (filters, pages).</summary>
    Task<Result<PagedResult<GlobalAuditEntryDto>>> SearchAuditAsync(AuditSearchQuery query, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<OperatorBookingListItemDto>>> ListAsync(OperatorBookingQuery query, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> GetAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<AuditEntryDto>>> GetAuditAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> ConfirmAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> RejectAsync(Guid bookingId, ReasonRequest request, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> ExtendAsync(Guid bookingId, ExtendBookingRequest request, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> CancelAsync(Guid bookingId, ReasonRequest request, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> MarkNoShowAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> ReassignAsync(Guid bookingId, ReassignVehicleRequest request, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> UndoLastAsync(Guid bookingId, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> StartRentalAsync(Guid bookingId, StartRentalRequest request, CancellationToken cancellationToken = default);

    Task<Result<BookingDto>> FinishRentalAsync(Guid bookingId, FinishRentalRequest request, CancellationToken cancellationToken = default);

    /// <summary>The fees FinishRental would charge for these readings, and the deposit split. Read-only.</summary>
    Task<Result<ReturnPreviewDto>> PreviewReturnAsync(Guid bookingId, ReturnPreviewRequest request, CancellationToken cancellationToken = default);

    Task<Result<BookingPolicyDto>> GetPolicyAsync(Guid partnerId, CancellationToken cancellationToken = default);

    Task<Result<BookingPolicyDto>> UpdatePolicyAsync(Guid partnerId, BookingPolicyRequest request, CancellationToken cancellationToken = default);
}

internal sealed class OperatorBookingService(
    IBookingRepository repository,
    IBookingCommandInvoker invoker,
    BookingCommandFactory commands,
    IRentalFacade rentals,
    IPartnerDirectory partners,
    ICustomerDirectory customers,
    IFleetDirectory fleet,
    BookingPolicyProvider policies,
    TimeProvider timeProvider,
    IValidator<ReasonRequest> reasonValidator,
    IValidator<ExtendBookingRequest> extendValidator,
    IValidator<StartRentalRequest> startValidator,
    IValidator<FinishRentalRequest> finishValidator,
    IValidator<BookingPolicyRequest> policyValidator) : IBookingOperatorService
{
    public async Task<Result<PagedResult<OperatorBookingListItemDto>>> ListAsync(OperatorBookingQuery query, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 100);

        // Free text: the booking id here, the client in Identity, the vehicle in Fleet (by their public contracts).
        BookingTextMatch? text = null;
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var needle = query.Text.Trim();
            var customerIds = await customers.SearchCustomerIdsAsync(needle, 200, cancellationToken);
            var vehicles = query.PartnerId is { } partnerId
                ? await fleet.GetVehiclesByPartnerAsync(partnerId, cancellationToken)
                : await fleet.ListAllVehiclesAsync(cancellationToken);
            var vehicleIds = vehicles
                .Where(v => Normalize(v.RegistrationNumber).Contains(Normalize(needle)) || $"{v.Make} {v.Model}".Contains(needle, StringComparison.OrdinalIgnoreCase))
                .Select(v => v.VehicleId)
                .ToList();
            text = new BookingTextMatch(needle, customerIds, vehicleIds);
        }

        var (items, total) = await repository.ListAsync(query with { Page = page, PageSize = size }, timeProvider.GetUtcNow().UtcDateTime, text, cancellationToken);

        // Names for the table (one lookup per distinct client / vehicle of the page)
        var customerInfo = new Dictionary<Guid, CustomerInfo?>();
        foreach (var id in items.Select(b => b.CustomerId).Distinct()) customerInfo[id] = await customers.GetCustomerAsync(id, cancellationToken);
        var vehicleInfo = new Dictionary<Guid, FleetVehicleInfo?>();
        foreach (var id in items.Select(b => b.VehicleId).Distinct()) vehicleInfo[id] = await fleet.GetVehicleAsync(id, cancellationToken);

        var rows = items.Select(b =>
        {
            var c = customerInfo[b.CustomerId];
            var v = vehicleInfo[b.VehicleId];
            return new OperatorBookingListItemDto(
                b.Id, b.Status, b.CustomerId, c?.FullName, c?.Email, c?.Phone, b.PartnerId, b.VehicleId,
                v is null ? null : $"{v.Make} {v.Model}", v?.RegistrationNumber, b.VehicleClass, b.PickupLocationId, b.ReturnLocationId,
                b.PickupAt, b.ReturnAt, b.TotalPrice, b.NetPaid, b.Currency, b.PaymentMethod, b.HoldExpiresAt, b.CreatedAt);
        }).ToList();

        return new PagedResult<OperatorBookingListItemDto>(rows, page, size, total);
    }

    private static string Normalize(string plate) => plate.Replace(" ", "").ToUpperInvariant();

    public async Task<Result<ReturnPreviewDto>> PreviewReturnAsync(Guid bookingId, ReturnPreviewRequest request, CancellationToken cancellationToken = default)
    {
        var booking = await repository.GetAsync(bookingId, cancellationToken);
        if (booking is null) return BookingErrors.NotFound(bookingId);
        if (booking.Status != BookingStatus.Active) return booking.CanPerform(BookingAction.Complete).Error;
        if (request.Mileage < 0 || request.FuelLevelPercent is < 0 or > 100 || request.TrafficFines < 0 || request.ApprovedDamages < 0)
        {
            return Error.Validation("Booking.InvalidReturnReadings", "Mileage, fuel (0-100 %), fines and damages must not be negative.");
        }

        var policy = await policies.GetAsync(booking.PartnerId, cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var damages = request.ApprovedDamages > 0 ? new[] { new DamageFinding("daune aprobate", request.ApprovedDamages) } : [];

        // The same pure calculation FinishRental uses, on a report built from the readings (nothing is stored).
        var report = new InspectionReport(Guid.Empty, new VehicleCondition(request.Mileage, request.FuelLevelPercent, request.IsClean, null), damages, CompletedAt: now);
        var fees = ReturnFeeCalculator.Calculate(booking, policy, report, request.TrafficFines, now);
        var total = fees.Sum(f => f.Amount);
        var fromDeposit = booking.DepositHoldId is null ? 0m : Math.Min(total, booking.DepositAmount);

        return new ReturnPreviewDto(
            fees.Select(f => new BookingChargeDto(f.Kind, f.Description, f.Amount)).ToList(),
            total,
            booking.DepositAmount,
            fromDeposit,
            total - fromDeposit,
            booking.DepositHoldId is null ? 0m : booking.DepositAmount - fromDeposit,
            booking.Currency,
            booking.PickupMileage,
            booking.PickupFuelLevel,
            booking.PickupMileage is { } start ? Math.Max(0, request.Mileage - start) : 0,
            policy.IncludedKmPerDay * booking.ChargedDays,
            now,
            Math.Max(0, Math.Round((now - booking.ReturnAt).TotalHours, 1)));
    }

    public async Task<Result<BookingDto>> GetAsync(Guid bookingId, CancellationToken cancellationToken = default)
    {
        var booking = await repository.GetAsync(bookingId, cancellationToken);
        return booking is null ? BookingErrors.NotFound(bookingId) : booking.ToDto();
    }

    public async Task<Result<PagedResult<GlobalAuditEntryDto>>> SearchAuditAsync(AuditSearchQuery query, CancellationToken cancellationToken = default)
    {
        query = query with { Page = Math.Max(1, query.Page), PageSize = Math.Clamp(query.PageSize, 1, 200) };
        var (items, total) = await repository.SearchAuditAsync(query, cancellationToken);
        return new PagedResult<GlobalAuditEntryDto>(items.Select(a => new GlobalAuditEntryDto(a.Id, a.BookingId, a.PartnerId, a.Action, a.Kind, a.Parameters, a.Succeeded,
            a.ErrorCode, a.IsUndone, a.PerformedBy, a.PerformedByRole, a.PerformedAt)).ToList(), query.Page, query.PageSize, total);
    }

    public async Task<Result<IReadOnlyList<AuditEntryDto>>> GetAuditAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        Result.Success<IReadOnlyList<AuditEntryDto>>((await repository.ListAuditAsync(bookingId, cancellationToken)).Select(a => a.ToDto()).ToList());

    public Task<Result<BookingDto>> ConfirmAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        RunAsync(commands.Confirm(bookingId), cancellationToken);

    public async Task<Result<BookingDto>> RejectAsync(Guid bookingId, ReasonRequest request, CancellationToken cancellationToken = default) =>
        await reasonValidator.ValidateToErrorAsync(request, cancellationToken) is { } error
            ? error
            : await RunAsync(commands.Reject(bookingId, request), cancellationToken);

    public async Task<Result<BookingDto>> ExtendAsync(Guid bookingId, ExtendBookingRequest request, CancellationToken cancellationToken = default) =>
        await extendValidator.ValidateToErrorAsync(request, cancellationToken) is { } error
            ? error
            : await RunAsync(commands.Extend(bookingId, request), cancellationToken);

    public async Task<Result<BookingDto>> CancelAsync(Guid bookingId, ReasonRequest request, CancellationToken cancellationToken = default) =>
        await reasonValidator.ValidateToErrorAsync(request, cancellationToken) is { } error
            ? error
            : await RunAsync(commands.Cancel(bookingId, request), cancellationToken);

    public Task<Result<BookingDto>> MarkNoShowAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        RunAsync(commands.MarkNoShow(bookingId), cancellationToken);

    public Task<Result<BookingDto>> ReassignAsync(Guid bookingId, ReassignVehicleRequest request, CancellationToken cancellationToken = default) =>
        RunAsync(commands.Reassign(bookingId, request), cancellationToken);

    public async Task<Result<BookingDto>> UndoLastAsync(Guid bookingId, CancellationToken cancellationToken = default) =>
        Map(await invoker.UndoLastAsync(bookingId, cancellationToken));

    public async Task<Result<BookingDto>> StartRentalAsync(Guid bookingId, StartRentalRequest request, CancellationToken cancellationToken = default) =>
        await startValidator.ValidateToErrorAsync(request, cancellationToken) is { } error
            ? error
            : Map(await rentals.StartRentalAsync(bookingId, request, cancellationToken));

    public async Task<Result<BookingDto>> FinishRentalAsync(Guid bookingId, FinishRentalRequest request, CancellationToken cancellationToken = default) =>
        await finishValidator.ValidateToErrorAsync(request, cancellationToken) is { } error
            ? error
            : Map(await rentals.FinishRentalAsync(bookingId, request, cancellationToken));

    public async Task<Result<BookingPolicyDto>> GetPolicyAsync(Guid partnerId, CancellationToken cancellationToken = default)
    {
        var stored = await repository.GetPolicyAsync(partnerId, cancellationToken);
        return stored is null ? BookingPolicy.CreateDefault(partnerId).ToDto(isDefault: true) : stored.ToDto(isDefault: false);
    }

    public async Task<Result<BookingPolicyDto>> UpdatePolicyAsync(Guid partnerId, BookingPolicyRequest r, CancellationToken cancellationToken = default)
    {
        if (await policyValidator.ValidateToErrorAsync(r, cancellationToken) is { } error) return error;
        if (!await partners.PartnerExistsAsync(partnerId, cancellationToken)) return Error.NotFound("Booking.PartnerNotFound", $"Partner '{partnerId}' was not found.");

        var policy = await repository.GetPolicyAsync(partnerId, cancellationToken);
        if (policy is null)
        {
            policy = BookingPolicy.CreateDefault(partnerId);
            repository.AddPolicy(policy);
        }

        policy.Update(r.HoldMinutes, r.BufferMinutes, r.NoShowToleranceMinutes, r.NoShowPenaltyPercent,
            r.CancellationTiers.Select(t => new CancellationTier(t.MinHoursBeforePickup, t.PenaltyPercent)),
            r.MinDriverAge, r.MinLicenseYears, r.PremiumMinDriverAge, r.PremiumMinLicenseYears,
            r.IncludedKmPerDay, r.ExtraKmFee, r.FuelFeePerPercent, r.LateReturnGraceMinutes, r.LateFeePerHour, r.CleaningFee);

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : policy.ToDto(isDefault: false);
    }

    private async Task<Result<BookingDto>> RunAsync(IBookingCommand command, CancellationToken cancellationToken) =>
        Map(await invoker.ExecuteAsync(command, cancellationToken));

    private static Result<BookingDto> Map(Result<Booking> result) => result.IsFailure ? result.Error : result.Value.ToDto();
}

/// <summary>
/// PROXY (spec §12, #9) — the multi-tenant protection proxy, as in Partners, Fleet and Pricing.
/// Admin: every company. Operator: only bookings of their own company (others → 404). Other roles: 403.
/// </summary>
internal sealed class TenantBookingOperatorServiceProxy(IBookingOperatorService inner, ICurrentUser currentUser) : IBookingOperatorService
{
    public Task<Result<PagedResult<OperatorBookingListItemDto>>> ListAsync(OperatorBookingQuery query, CancellationToken ct = default)
    {
        if (currentUser.IsAdmin()) return inner.ListAsync(query, ct);
        if (!IsStaff || currentUser.PartnerId is not { } ownPartnerId) return Task.FromResult<Result<PagedResult<OperatorBookingListItemDto>>>(BookingErrors.Forbidden);

        // Whatever partner filter was sent, an operator only lists its own company.
        return inner.ListAsync(query with { PartnerId = ownPartnerId }, ct);
    }

    public Task<Result<PagedResult<GlobalAuditEntryDto>>> SearchAuditAsync(AuditSearchQuery query, CancellationToken ct = default)
    {
        if (currentUser.IsAdmin()) return inner.SearchAuditAsync(query, ct);
        if (!IsStaff || currentUser.PartnerId is not { } ownPartnerId) return Task.FromResult<Result<PagedResult<GlobalAuditEntryDto>>>(BookingErrors.Forbidden);
        return inner.SearchAuditAsync(query with { PartnerId = ownPartnerId }, ct);
    }

    public Task<Result<BookingDto>> GetAsync(Guid id, CancellationToken ct = default) => Guarded(id, () => inner.GetAsync(id, ct), ct);

    public async Task<Result<IReadOnlyList<AuditEntryDto>>> GetAuditAsync(Guid id, CancellationToken ct = default) =>
        await CheckBookingAsync(id, ct) is { } error ? error : await inner.GetAuditAsync(id, ct);

    public Task<Result<BookingDto>> ConfirmAsync(Guid id, CancellationToken ct = default) => Guarded(id, () => inner.ConfirmAsync(id, ct), ct);

    public Task<Result<BookingDto>> RejectAsync(Guid id, ReasonRequest r, CancellationToken ct = default) => Guarded(id, () => inner.RejectAsync(id, r, ct), ct);

    public Task<Result<BookingDto>> ExtendAsync(Guid id, ExtendBookingRequest r, CancellationToken ct = default) => Guarded(id, () => inner.ExtendAsync(id, r, ct), ct);

    public Task<Result<BookingDto>> CancelAsync(Guid id, ReasonRequest r, CancellationToken ct = default) => Guarded(id, () => inner.CancelAsync(id, r, ct), ct);

    public Task<Result<BookingDto>> MarkNoShowAsync(Guid id, CancellationToken ct = default) => Guarded(id, () => inner.MarkNoShowAsync(id, ct), ct);

    public Task<Result<BookingDto>> ReassignAsync(Guid id, ReassignVehicleRequest r, CancellationToken ct = default) => Guarded(id, () => inner.ReassignAsync(id, r, ct), ct);

    public Task<Result<BookingDto>> UndoLastAsync(Guid id, CancellationToken ct = default) => Guarded(id, () => inner.UndoLastAsync(id, ct), ct);

    public Task<Result<BookingDto>> StartRentalAsync(Guid id, StartRentalRequest r, CancellationToken ct = default) => Guarded(id, () => inner.StartRentalAsync(id, r, ct), ct);

    public Task<Result<BookingDto>> FinishRentalAsync(Guid id, FinishRentalRequest r, CancellationToken ct = default) => Guarded(id, () => inner.FinishRentalAsync(id, r, ct), ct);

    public async Task<Result<ReturnPreviewDto>> PreviewReturnAsync(Guid id, ReturnPreviewRequest r, CancellationToken ct = default) =>
        await CheckBookingAsync(id, ct) is { } error ? error : await inner.PreviewReturnAsync(id, r, ct);

    public Task<Result<BookingPolicyDto>> GetPolicyAsync(Guid partnerId, CancellationToken ct = default) =>
        CheckPartner(partnerId) is { } error ? Task.FromResult<Result<BookingPolicyDto>>(error) : inner.GetPolicyAsync(partnerId, ct);

    public Task<Result<BookingPolicyDto>> UpdatePolicyAsync(Guid partnerId, BookingPolicyRequest r, CancellationToken ct = default) =>
        CheckPartner(partnerId) is { } error ? Task.FromResult<Result<BookingPolicyDto>>(error) : inner.UpdatePolicyAsync(partnerId, r, ct);

    private bool IsStaff => currentUser.IsInRole(UserRole.Admin, UserRole.Operator);

    private Error? CheckPartner(Guid partnerId) =>
        !IsStaff ? BookingErrors.Forbidden
        : currentUser.CanAccessPartner(partnerId) ? null
        : Error.NotFound("Booking.PartnerNotFound", $"Partner '{partnerId}' was not found.");

    /// <summary>Loads the booking through the real service to learn its company, then applies the tenant rule.</summary>
    private async Task<Error?> CheckBookingAsync(Guid bookingId, CancellationToken ct)
    {
        if (!IsStaff) return BookingErrors.Forbidden;

        var booking = await inner.GetAsync(bookingId, ct);
        if (booking.IsFailure) return booking.Error;

        return currentUser.CanAccessPartner(booking.Value.PartnerId) ? null : BookingErrors.NotFound(bookingId);
    }

    private async Task<Result<BookingDto>> Guarded(Guid bookingId, Func<Task<Result<BookingDto>>> call, CancellationToken ct) =>
        await CheckBookingAsync(bookingId, ct) is { } error ? error : await call();
}
