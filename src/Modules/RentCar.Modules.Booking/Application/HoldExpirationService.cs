using Microsoft.Extensions.Logging;

namespace RentCar.Modules.Bookings.Application;

/// <summary>Expires holds whose 15 minutes have passed without payment, freeing the vehicle. Run periodically.</summary>
public sealed class HoldExpirationService(IBookingRepository repository, TimeProvider timeProvider, ILogger<HoldExpirationService> logger)
{
    public const int BatchSize = 200;

    /// <returns>Number of bookings expired.</returns>
    public async Task<int> ExpireDueHoldsAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var due = await repository.ListExpiredHoldsAsync(now, BatchSize, cancellationToken);

        var expired = due.Count(booking => booking.Expire(now).IsSuccess);
        if (expired == 0)
        {
            return 0;
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            logger.LogWarning("Expiring {Count} holds failed: {Error}", expired, saved.Error.Message);
            return 0;
        }

        logger.LogInformation("Expired {Count} unpaid booking hold(s).", expired);
        return expired;
    }
}
