namespace RentCar.Shared.Contracts;

/// <summary>What other modules may know about a booking. Implemented by Booking.</summary>
/// <param name="Status">Booking status name (Draft, Held, …, Active, Completed …).</param>
public sealed record BookingInfo(
    Guid BookingId,
    Guid PartnerId,
    Guid CustomerId,
    Guid VehicleId,
    string Status,
    DateTime PickupAt,
    DateTime ReturnAt,
    IReadOnlyList<RentalExtraSelection> Extras,
    int? PickupMileage,
    int? PickupFuelLevel)
{
    public bool HasExtra(ExtraType type) => Extras.Any(e => e.Type == type);

    /// <summary>The FullInsurance extra was bought: the client does not pay for damages.</summary>
    public bool HasFullInsurance => HasExtra(ExtraType.FullInsurance);
}

public interface IBookingDirectory
{
    Task<BookingInfo?> GetBookingAsync(Guid bookingId, CancellationToken cancellationToken = default);

    /// <summary>Bookings of the vehicle returned in [<paramref name="fromUtc"/>, <paramref name="toUtc"/>) and completed (for revenue).</summary>
    Task<IReadOnlyList<BookingInfo>> ListCompletedBookingsOfVehicleAsync(Guid vehicleId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    /// <summary>Confirmed bookings with the pickup in [<paramref name="fromUtc"/>, <paramref name="toUtc"/>) (reminders).</summary>
    Task<IReadOnlyList<BookingInfo>> ListConfirmedPickingUpAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    /// <summary>Active rentals whose return time is before <paramref name="beforeUtc"/> (late returns).</summary>
    Task<IReadOnlyList<BookingInfo>> ListActiveReturningBeforeAsync(DateTime beforeUtc, CancellationToken cancellationToken = default);
}

/// <param name="NewVehicleId">The vehicle the booking was moved to; null when it could not be moved.</param>
/// <param name="Alternatives">When it could not be moved: other free vehicles at the pickup location (any class), for the client.</param>
public sealed record BookingReassignmentResult(
    Guid BookingId,
    Guid CustomerId,
    DateTime PickupAt,
    DateTime ReturnAt,
    Guid? NewVehicleId,
    string? NewVehicleDescription,
    string? FailureReason,
    IReadOnlyList<string> Alternatives,
    bool IsActiveRental = false)
{
    public bool Moved => NewVehicleId is not null;
}

/// <summary>
/// Booking side of "a vehicle goes to service" (spec §8): every booking holding the vehicle in the interval is moved
/// to another free vehicle of the same class and pickup location with the existing ReassignVehicle command
/// (validation, audit, undo, contract addendum). Implemented by Booking.
/// </summary>
public interface IVehicleBookingsReassigner
{
    Task<IReadOnlyList<BookingReassignmentResult>> ReassignAffectedBookingsAsync(Guid vehicleId, DateTime fromUtc, DateTime untilUtc, string reason, CancellationToken cancellationToken = default);
}
