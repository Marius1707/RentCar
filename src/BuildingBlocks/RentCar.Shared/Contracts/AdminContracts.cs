namespace RentCar.Shared.Contracts;

/// <summary>
/// One action of a platform Admin (any change made through the API: a POST / PUT / PATCH / DELETE), recorded by the host's
/// <c>AdminAuditFilter</c> after the action ran. <paramref name="Details"/> holds the action's arguments as JSON with the
/// secrets removed (passwords, codes, tokens, images).
/// </summary>
public sealed record AdminAuditRecord(
    Guid? ActorId,
    string Action,
    string Method,
    string Path,
    int StatusCode,
    string? Details,
    string? CorrelationId,
    DateTime AtUtc);

/// <summary>The global journal of the Admin's actions (implemented by Identity, which owns the users).</summary>
public interface IAdminAuditLog
{
    Task RecordAsync(AdminAuditRecord record, CancellationToken cancellationToken = default);
}
