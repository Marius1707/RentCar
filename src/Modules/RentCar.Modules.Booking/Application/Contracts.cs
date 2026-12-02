using RentCar.Modules.Bookings.Domain;

namespace RentCar.Modules.Bookings.Application;

// ---- Requests ----

/// <summary>A pickup / return interval (UTC), validated by one shared validator.</summary>
public interface IRentalInterval
{
    DateTime PickupAt { get; }

    DateTime ReturnAt { get; }
}

public sealed record AvailabilityQuery : IRentalInterval
{
    public Guid LocationId { get; init; }

    /// <summary>UTC.</summary>
    public DateTime PickupAt { get; init; }

    /// <summary>UTC.</summary>
    public DateTime ReturnAt { get; init; }

    public Guid? PartnerId { get; init; }

    public VehicleClass? Class { get; init; }

    public Transmission? Transmission { get; init; }

    public FuelType? FuelType { get; init; }

    public int? MinSeats { get; init; }

    public IReadOnlyList<string>? Features { get; init; }

    /// <summary>Maximum total price (rental, without extras).</summary>
    public decimal? MaxTotalPrice { get; init; }
}

public sealed record BookingExtraRequest(ExtraType Type, int Quantity = 1);

/// <param name="ReturnLocationId">Another location of the same company (one-way, with a fee); defaults to the pickup location.</param>
public sealed record CreateBookingRequest(
    Guid VehicleId,
    DateTime PickupAt,
    DateTime ReturnAt,
    Guid? ReturnLocationId,
    IReadOnlyList<BookingExtraRequest>? Extras,
    string? PromoCode) : IRentalInterval;

public sealed record RebookRequest(DateTime PickupAt, DateTime ReturnAt) : IRentalInterval;

public sealed record ReasonRequest(string Reason);

public sealed record ExtendBookingRequest(DateTime NewReturnAt);

public sealed record ReassignVehicleRequest(Guid VehicleId);

/// <param name="DepositMethod">How the deposit is taken; defaults to the booking's payment method.</param>
/// <param name="CardToken">Card presented at the counter (Card deposit).</param>
public sealed record StartRentalRequest(int Mileage, int FuelLevelPercent, string? Notes, PaymentMethod? DepositMethod = null, string? CardToken = null);

public sealed record PayBookingRequest(PaymentMethod Method, string? CardToken = null);

public sealed record FinishRentalRequest(int Mileage, int FuelLevelPercent, bool IsClean, decimal TrafficFines, string? Notes);

public sealed record OperatorBookingQuery
{
    public Guid? PartnerId { get; init; }

    public BookingStatus? Status { get; init; }

    public Guid? VehicleId { get; init; }

    public DateTime? From { get; init; }

    public DateTime? To { get; init; }

    /// <summary>Confirmed bookings whose pickup time has passed (candidates for no-show).</summary>
    public bool OverduePickup { get; init; }

    /// <summary>Active rentals whose return time has passed (late returns).</summary>
    public bool OverdueReturn { get; init; }

    /// <summary>Latest pickup first (the booking table); otherwise the earliest pickup first (today's lists).</summary>
    public bool NewestFirst { get; init; }

    public Guid? CustomerId { get; init; }

    /// <summary>Part of the booking id, the client's name / e-mail / phone, or the vehicle's plate / make / model.</summary>
    public string? Text { get; init; }

    /// <summary>Pickup time in [PickupFrom, PickupTo) (UTC), e.g. today's pickups.</summary>
    public DateTime? PickupFrom { get; init; }

    public DateTime? PickupTo { get; init; }

    /// <summary>Return time in [ReturnFrom, ReturnTo) (UTC), e.g. today's returns.</summary>
    public DateTime? ReturnFrom { get; init; }

    public DateTime? ReturnTo { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 20;
}

public sealed record CancellationTierDto(int MinHoursBeforePickup, decimal PenaltyPercent);

public sealed record BookingPolicyRequest(
    int HoldMinutes,
    int BufferMinutes,
    int NoShowToleranceMinutes,
    decimal NoShowPenaltyPercent,
    IReadOnlyList<CancellationTierDto> CancellationTiers,
    int MinDriverAge,
    int MinLicenseYears,
    int PremiumMinDriverAge,
    int PremiumMinLicenseYears,
    int IncludedKmPerDay,
    decimal ExtraKmFee,
    decimal FuelFeePerPercent,
    int LateReturnGraceMinutes,
    decimal LateFeePerHour,
    decimal CleaningFee);

// ---- Responses ----

public sealed record AvailableVehicleDto(
    Guid VehicleId,
    Guid PartnerId,
    Guid LocationId,
    string Make,
    string Model,
    VehicleClass Class,
    FuelType FuelType,
    Transmission Transmission,
    int Seats,
    IReadOnlyList<string> Features,
    decimal TotalPrice,
    decimal Deposit,
    string Currency,
    int Year = 0,
    string Color = "",
    IReadOnlyList<string>? Photos = null,
    string? PartnerName = null,
    string? LocationName = null,
    string? LocationCity = null);

public sealed record BookingExtraDto(ExtraType Type, int Quantity);

public sealed record BookingPriceLineDto(string Kind, string Description, decimal Amount);

public sealed record BookingChargeDto(BookingChargeKind Kind, string Description, decimal Amount);

public sealed record BookingDto(
    Guid Id,
    BookingStatus Status,
    Guid CustomerId,
    Guid PartnerId,
    Guid VehicleId,
    VehicleClass VehicleClass,
    Guid PickupLocationId,
    Guid ReturnLocationId,
    DateTime PickupAt,
    DateTime ReturnAt,
    DateTime BlockedUntil,
    DateTime? HoldExpiresAt,
    IReadOnlyList<BookingExtraDto> Extras,
    string? PromoCode,
    string Currency,
    decimal TotalPrice,
    decimal DepositAmount,
    IReadOnlyList<BookingPriceLineDto> PriceLines,
    decimal PaidAmount,
    decimal RefundedAmount,
    IReadOnlyList<BookingChargeDto> Charges,
    string? CancellationReason,
    string? RejectionReason,
    string? ContractNumber,
    DateTime? ConfirmedAt,
    DateTime? StartedAt,
    DateTime? ReturnedAt,
    Guid? RebookedFromId,
    DateTime CreatedAt,
    PaymentMethod? PaymentMethod = null,
    int? PickupMileage = null,
    int? PickupFuelLevel = null);

public sealed record BookingSummaryDto(
    Guid Id,
    BookingStatus Status,
    Guid CustomerId,
    Guid PartnerId,
    Guid VehicleId,
    DateTime PickupAt,
    DateTime ReturnAt,
    decimal TotalPrice,
    string Currency);

public sealed record AuditEntryDto(
    Guid Id,
    string Action,
    AuditEntryKind Kind,
    string Parameters,
    bool Succeeded,
    string? ErrorCode,
    bool SupportsUndo,
    bool IsUndone,
    Guid? PerformedBy,
    string? PerformedByRole,
    DateTime PerformedAt);

/// <summary>The global audit journal of the booking commands (Admin: every company; Operator: its own).</summary>
public sealed record AuditSearchQuery
{
    public Guid? PartnerId { get; init; }

    public Guid? BookingId { get; init; }

    /// <summary>Exact command name, e.g. "Confirm", "Cancel".</summary>
    public string? Action { get; init; }

    public Guid? PerformedBy { get; init; }

    public bool? Succeeded { get; init; }

    public DateTime? From { get; init; }

    public DateTime? To { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 50;

    /// <summary>The conditions (shared by the EF repository and the in-memory one of the tests).</summary>
    public IQueryable<BookingAuditEntry> Apply(IQueryable<BookingAuditEntry> entries)
    {
        if (PartnerId is { } partnerId) entries = entries.Where(a => a.PartnerId == partnerId);
        if (BookingId is { } bookingId) entries = entries.Where(a => a.BookingId == bookingId);
        if (!string.IsNullOrWhiteSpace(Action)) entries = entries.Where(a => a.Action == Action);
        if (PerformedBy is { } by) entries = entries.Where(a => a.PerformedBy == by);
        if (Succeeded is { } ok) entries = entries.Where(a => a.Succeeded == ok);
        if (From is { } from) entries = entries.Where(a => a.PerformedAt >= from);
        if (To is { } to) entries = entries.Where(a => a.PerformedAt < to);
        return entries;
    }
}

public sealed record GlobalAuditEntryDto(Guid Id, Guid BookingId, Guid PartnerId, string Action, AuditEntryKind Kind, string Parameters, bool Succeeded,
    string? ErrorCode, bool IsUndone, Guid? PerformedBy, string? PerformedByRole, DateTime PerformedAt);

public sealed record BookingPolicyDto(Guid PartnerId, bool IsDefault, BookingPolicyRequest Settings);

internal static class BookingMappings
{
    public static BookingDto ToDto(this Booking b) => new(
        b.Id, b.Status, b.CustomerId, b.PartnerId, b.VehicleId, b.VehicleClass, b.PickupLocationId, b.ReturnLocationId,
        b.PickupAt, b.ReturnAt, b.BlockedUntil, b.HoldExpiresAt,
        b.Extras.Select(e => new BookingExtraDto(e.Type, e.Quantity)).ToList(),
        b.PromoCode, b.Currency, b.TotalPrice, b.DepositAmount,
        b.PriceLines.Select(l => new BookingPriceLineDto(l.Kind, l.Description, l.Amount)).ToList(),
        b.PaidAmount, b.RefundedAmount,
        b.Charges.Select(c => new BookingChargeDto(c.Kind, c.Description, c.Amount)).ToList(),
        b.CancellationReason, b.RejectionReason, b.ContractNumber, b.ConfirmedAt, b.StartedAt, b.ReturnedAt,
        b.RebookedFromId, b.CreatedAt, b.PaymentMethod, b.PickupMileage, b.PickupFuelLevel);

    public static BookingSummaryDto ToSummary(this Booking b) =>
        new(b.Id, b.Status, b.CustomerId, b.PartnerId, b.VehicleId, b.PickupAt, b.ReturnAt, b.TotalPrice, b.Currency);

    public static AuditEntryDto ToDto(this BookingAuditEntry a) =>
        new(a.Id, a.Action, a.Kind, a.Parameters, a.Succeeded, a.ErrorCode, a.SupportsUndo, a.IsUndone, a.PerformedBy, a.PerformedByRole, a.PerformedAt);

    public static BookingPolicyDto ToDto(this BookingPolicy p, bool isDefault) => new(p.PartnerId, isDefault, new BookingPolicyRequest(
        p.HoldMinutes, p.BufferMinutes, p.NoShowToleranceMinutes, p.NoShowPenaltyPercent,
        p.CancellationTiers.Select(t => new CancellationTierDto(t.MinHoursBeforePickup, t.PenaltyPercent)).ToList(),
        p.MinDriverAge, p.MinLicenseYears, p.PremiumMinDriverAge, p.PremiumMinLicenseYears,
        p.IncludedKmPerDay, p.ExtraKmFee, p.FuelFeePerPercent, p.LateReturnGraceMinutes, p.LateFeePerHour, p.CleaningFee));
}

/// <summary>What cancelling now would cost (the company's policy by the time left before pickup), shown before the client confirms.</summary>
/// <param name="CanCancel">The booking's state allows cancellation.</param>
/// <param name="Paid">Net amount paid so far; the penalty applies to it.</param>
public sealed record CancellationPreviewDto(
    bool CanCancel,
    decimal Paid,
    decimal PenaltyPercent,
    decimal Penalty,
    decimal Refund,
    string Currency,
    DateTime PickupAt,
    double HoursBeforePickup,
    IReadOnlyList<CancellationTierDto> Tiers);

/// <summary>A row of the operator's booking table: the booking with the client and the vehicle it refers to.</summary>
public sealed record OperatorBookingListItemDto(
    Guid Id,
    BookingStatus Status,
    Guid CustomerId,
    string? CustomerName,
    string? CustomerEmail,
    string? CustomerPhone,
    Guid PartnerId,
    Guid VehicleId,
    string? VehicleName,
    string? RegistrationNumber,
    VehicleClass VehicleClass,
    Guid PickupLocationId,
    Guid ReturnLocationId,
    DateTime PickupAt,
    DateTime ReturnAt,
    decimal TotalPrice,
    decimal PaidAmount,
    string Currency,
    PaymentMethod? PaymentMethod,
    DateTime? HoldExpiresAt,
    DateTime CreatedAt);

/// <summary>Readings of the return (what FinishRental will receive) and the damage charges already approved in Inspections.</summary>
public sealed record ReturnPreviewRequest(int Mileage, int FuelLevelPercent, bool IsClean, decimal TrafficFines, decimal ApprovedDamages = 0);

/// <summary>The fees FinishRental would charge now (company policy) and how the deposit would cover them. Nothing is changed.</summary>
public sealed record ReturnPreviewDto(
    IReadOnlyList<BookingChargeDto> Charges,
    decimal TotalFees,
    decimal DepositAmount,
    decimal FromDeposit,
    decimal ToCharge,
    decimal DepositReleased,
    string Currency,
    int? PickupMileage,
    int? PickupFuelLevel,
    int DrivenKm,
    int IncludedKm,
    DateTime ReturnedAt,
    double HoursLate);
