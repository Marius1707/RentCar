using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Events;
using RentCar.Shared.Time;

namespace RentCar.Modules.Identity.Application;

/// <summary>
/// Awards loyalty points when a rental is completed (event from Booking, delivered by the outbox).
/// Idempotent: one <see cref="LoyaltyTransaction"/> per booking.
/// </summary>
internal sealed class LoyaltyPointsHandler(
    IUserRepository users,
    IOptions<LoyaltyProgram> program,
    IClock clock,
    ILogger<LoyaltyPointsHandler> logger) : IDomainEventHandler<BookingRentalCompletedIntegrationEvent>
{
    public async Task HandleAsync(BookingRentalCompletedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        if (e.CustomerId == Guid.Empty || await users.LoyaltyAwardedAsync(e.BookingId, cancellationToken))
        {
            return;
        }

        var user = await users.GetByIdAsync(e.CustomerId, cancellationToken);
        if (user?.ClientProfile is null)
        {
            logger.LogWarning("Loyalty: client {CustomerId} of booking {BookingId} not found.", e.CustomerId, e.BookingId);
            return;
        }

        var points = user.AwardLoyaltyPoints(e.RentalTotal, program.Value);
        users.AddLoyaltyTransaction(new LoyaltyTransaction(user.Id, e.BookingId, points, clock.UtcNow));

        var saved = await users.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            // Let the outbox retry.
            throw new InvalidOperationException($"Loyalty points for booking {e.BookingId} not saved: {saved.Error.Message}");
        }

        logger.LogInformation("Client {CustomerId}: +{Points} loyalty points (booking {BookingId}), tier {Tier}.",
            user.Id, points, e.BookingId, user.ClientProfile.LoyaltyTier);
    }
}
