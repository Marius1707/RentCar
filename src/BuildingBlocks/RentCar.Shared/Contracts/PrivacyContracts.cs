using RentCar.Shared.Events;

namespace RentCar.Shared.Contracts;

// GDPR / Law no. 133 (Republic of Moldova): export of a client's personal data and erasure (anonymisation).

/// <summary>
/// A client's personal data was erased (Identity, through its outbox). Every module anonymises what it holds about the client
/// and is not obliged by law to keep: financial documents (invoices, payments) and signed contracts stay, the rest goes.
/// Handlers must be idempotent.
/// </summary>
public sealed record CustomerErasedIntegrationEvent(Guid CustomerId, DateTime OccurredOnUtc) : IIntegrationEvent;

/// <summary>One module's part of a client's data export (GDPR art. 15 / 20). Implemented by every module that holds client data.</summary>
public interface IPersonalDataExporter
{
    /// <summary>File name inside the export archive, e.g. "booking".</summary>
    string Section { get; }

    /// <summary>The client's data held by the module (serialised as JSON), or null when there is none.</summary>
    Task<object?> ExportAsync(Guid customerId, CancellationToken cancellationToken = default);
}

/// <param name="LastRentalEndUtc">Return of the last completed rental; null when the client never rented.</param>
public sealed record CustomerBookingActivity(Guid CustomerId, bool HasOpenBookings, DateTime? LastRentalEndUtc);

/// <summary>What Identity needs from Booking for erasure (no open booking) and retention (months since the last rental). Implemented by Booking.</summary>
public interface ICustomerBookingActivity
{
    Task<IReadOnlyList<CustomerBookingActivity>> GetAsync(IReadOnlyCollection<Guid> customerIds, CancellationToken cancellationToken = default);
}
