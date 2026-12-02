using System.Globalization;
using Microsoft.Extensions.Logging;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Time;

namespace RentCar.Modules.Maintenance.Application.Mediation;

/// <summary>A vehicle is going to service: why, for how long.</summary>
public sealed record ServiceEntry(Guid VehicleId, Guid PartnerId, HoldReason Reason, Guid? WorkOrderId, string Description, DateTime FromUtc, DateTime UntilUtc);

public sealed record ServiceEntryOutcome(Guid HoldId, IReadOnlyList<BookingReassignmentResult> Bookings);

/// <summary>A vehicle may come back from service (if nothing else keeps it there).</summary>
public sealed record ServiceExit(Guid VehicleId, HoldReason Reason, Guid? WorkOrderId, string Note);

/// <summary>What a colleague tells the mediator.</summary>
public abstract record MaintenanceSignal;

/// <summary>Bookings colleague: this booking could not be moved to another vehicle.</summary>
public sealed record BookingNotMoved(BookingReassignmentResult Booking, ServiceEntry Entry) : MaintenanceSignal;

/// <summary>
/// MEDIATOR (spec §12, reserve pattern): what happens when a vehicle goes to service or comes back. The colleagues —
/// fleet availability, the bookings and the client notification — never talk to each other, only to the mediator,
/// which decides the order and who reacts to what.
/// </summary>
public interface IMaintenanceMediator
{
    /// <summary>Vehicle out of service (Fleet → InService), affected bookings reassigned, clients without an alternative notified.</summary>
    Task<ServiceEntryOutcome> VehicleEnteringServiceAsync(ServiceEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Releases the reason; when it was the last one, Fleet → Available. Returns whether the vehicle is free again.</summary>
    Task<bool> VehicleLeavingServiceAsync(ServiceExit exit, CancellationToken cancellationToken = default);

    /// <summary>Colleagues report here.</summary>
    Task NotifyAsync(MaintenanceColleague sender, MaintenanceSignal signal, CancellationToken cancellationToken = default);
}

/// <summary>A participant that only knows the mediator.</summary>
public abstract class MaintenanceColleague
{
    protected IMaintenanceMediator Mediator { get; private set; } = null!;

    internal void JoinMediator(IMaintenanceMediator mediator) => Mediator = mediator;
}

internal sealed class MaintenanceMediator : IMaintenanceMediator
{
    private readonly FleetAvailabilityColleague _fleet;
    private readonly BookingsColleague _bookings;
    private readonly ClientNotificationColleague _clients;
    private readonly ILogger<MaintenanceMediator> _logger;

    public MaintenanceMediator(FleetAvailabilityColleague fleet, BookingsColleague bookings, ClientNotificationColleague clients, ILogger<MaintenanceMediator> logger)
    {
        _fleet = fleet;
        _bookings = bookings;
        _clients = clients;
        _logger = logger;
        foreach (var colleague in new MaintenanceColleague[] { fleet, bookings, clients })
        {
            colleague.JoinMediator(this);
        }
    }

    public async Task<ServiceEntryOutcome> VehicleEnteringServiceAsync(ServiceEntry entry, CancellationToken cancellationToken = default)
    {
        var hold = await _fleet.TakeOutOfServiceAsync(entry, cancellationToken);
        var bookings = await _bookings.ReassignAffectedAsync(entry, cancellationToken); // reports BookingNotMoved back here
        _logger.LogInformation("Vehicle {VehicleId} enters service ({Reason}): {Moved}/{Total} booking(s) moved",
            entry.VehicleId, entry.Reason, bookings.Count(b => b.Moved), bookings.Count);
        return new ServiceEntryOutcome(hold.Id, bookings);
    }

    public Task<bool> VehicleLeavingServiceAsync(ServiceExit exit, CancellationToken cancellationToken = default) =>
        _fleet.PutBackInServiceAsync(exit, cancellationToken);

    public Task NotifyAsync(MaintenanceColleague sender, MaintenanceSignal signal, CancellationToken cancellationToken = default) =>
        signal switch
        {
            BookingNotMoved { Booking.IsActiveRental: false } notMoved => _clients.NotifyNoAlternativeAsync(notMoved.Booking, notMoved.Entry, cancellationToken),
            _ => Task.CompletedTask
        };
}

/// <summary>Fleet side: holds (one per reason); the first open one sends the car to InService, the last released one brings it back.</summary>
internal sealed class FleetAvailabilityColleague(IMaintenanceRepository repository, IClock clock) : MaintenanceColleague
{
    public async Task<ServiceHold> TakeOutOfServiceAsync(ServiceEntry entry, CancellationToken cancellationToken)
    {
        var open = await repository.ListOpenHoldsAsync(entry.VehicleId, cancellationToken);
        if (open.FirstOrDefault(h => h.Reason == entry.Reason && h.WorkOrderId == entry.WorkOrderId) is { } existing)
        {
            return existing; // already out of service for this reason
        }

        var hold = ServiceHold.Start(entry.VehicleId, entry.PartnerId, entry.Reason, entry.WorkOrderId, entry.Description, entry.FromUtc, entry.UntilUtc,
            vehicleAlreadyHeld: open.Count > 0);
        repository.Add(hold);
        return hold;
    }

    public async Task<bool> PutBackInServiceAsync(ServiceExit exit, CancellationToken cancellationToken)
    {
        var open = await repository.ListOpenHoldsAsync(exit.VehicleId, cancellationToken);
        var releasing = open.Where(h => h.Reason == exit.Reason && (exit.WorkOrderId is null || h.WorkOrderId == exit.WorkOrderId)).ToList();
        var remaining = open.Count - releasing.Count;

        for (var i = 0; i < releasing.Count; i++)
        {
            releasing[i].Release(clock.UtcNow, exit.Note, lastOpenHold: remaining == 0 && i == releasing.Count - 1);
        }

        return remaining == 0;
    }
}

/// <summary>Booking side: the existing ReassignVehicle command, behind the Shared reassigner.</summary>
internal sealed class BookingsColleague(IVehicleBookingsReassigner reassigner) : MaintenanceColleague
{
    public async Task<IReadOnlyList<BookingReassignmentResult>> ReassignAffectedAsync(ServiceEntry entry, CancellationToken cancellationToken)
    {
        var results = await reassigner.ReassignAffectedBookingsAsync(entry.VehicleId, entry.FromUtc, entry.UntilUtc, entry.Description, cancellationToken);
        foreach (var notMoved in results.Where(r => !r.Moved))
        {
            await Mediator.NotifyAsync(this, new BookingNotMoved(notMoved, entry), cancellationToken);
        }

        return results;
    }
}

/// <summary>Tells a client that its car is going to service and no equivalent one was free, with the alternatives found.</summary>
internal sealed class ClientNotificationColleague(
    ICustomerDirectory customers,
    INotificationSender notifications,
    IClock clock,
    ILogger<ClientNotificationColleague> logger) : MaintenanceColleague
{
    public async Task NotifyNoAlternativeAsync(BookingReassignmentResult booking, ServiceEntry entry, CancellationToken cancellationToken)
    {
        var customer = await customers.GetCustomerAsync(booking.CustomerId, cancellationToken);
        if (customer is null)
        {
            logger.LogWarning("Booking {BookingId} could not be moved and its client was not found", booking.BookingId);
            return;
        }

        var when = clock.ToLocal(booking.PickupAt).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        var alternatives = booking.Alternatives.Count == 0
            ? "Momentan nu avem alte vehicule libere la această locație; vă rugăm să ne contactați pentru o altă dată sau o anulare fără penalizare."
            : $"Vă putem propune: {string.Join("; ", booking.Alternatives)}. Răspundeți la acest mesaj sau contactați-ne pentru a alege.";
        var sent = await notifications.SendAsync(new NotificationMessage(
            NotificationChannel.Email, customer.Email,
            "Modificare rezervare: vehiculul intră în service",
            $"Bună ziua, {customer.FullName}! Vehiculul rezervat pentru {when} intră în service ({entry.Description}) și nu am găsit un vehicul echivalent liber. {alternatives}",
            customer.UserId, Topic: NotificationTopics.BookingNotReassigned,
            IdempotencyKey: $"not-reassigned:{booking.BookingId:N}:{entry.FromUtc.Ticks}"), cancellationToken);

        if (sent.IsFailure) logger.LogWarning("Client of booking {BookingId} not notified: {Error}", booking.BookingId, sent.Error.Message);
    }
}
