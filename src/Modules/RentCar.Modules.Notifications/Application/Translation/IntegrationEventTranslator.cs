using System.Globalization;
using RentCar.Modules.Notifications.Application.Observers;
using RentCar.Shared.Events;
using RentCar.Shared.Time;

namespace RentCar.Modules.Notifications.Application.Translation;

/// <summary>Values the templates need, looked up through the other modules' public directories.</summary>
internal sealed class NotificationContext(IFleetDirectory fleet, IPartnerDirectory partners, IUserContactDirectory users, IClock clock)
{
    public string Local(DateTime utc) => clock.ToLocal(utc).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    public static string ShortId(Guid id) => id.ToString("N")[..8].ToUpperInvariant();

    public async Task<string> VehicleAsync(Guid vehicleId, CancellationToken cancellationToken) =>
        await fleet.GetVehicleAsync(vehicleId, cancellationToken) is { } v ? $"{v.Make} {v.Model} ({v.RegistrationNumber})" : ShortId(vehicleId);

    public async Task<string> CompanyAsync(Guid partnerId, CancellationToken cancellationToken) =>
        (await partners.GetPartnerAsync(partnerId, cancellationToken))?.Name ?? string.Empty;

    public async Task<string> CustomerAsync(Guid customerId, CancellationToken cancellationToken) =>
        (await users.GetAsync(customerId, cancellationToken))?.FullName ?? string.Empty;

    public async Task<Dictionary<string, string>> BookingDataAsync(Guid bookingId, Guid partnerId, Guid customerId, Guid vehicleId, DateTime pickupAt, DateTime returnAt,
        CancellationToken cancellationToken) => new()
    {
        ["Booking"] = ShortId(bookingId),
        ["Vehicle"] = await VehicleAsync(vehicleId, cancellationToken),
        ["Company"] = await CompanyAsync(partnerId, cancellationToken),
        ["Customer"] = await CustomerAsync(customerId, cancellationToken),
        ["PickupAt"] = Local(pickupAt),
        ["ReturnAt"] = Local(returnAt)
    };
}

/// <summary>
/// Feeds the OBSERVER subject: the integration events of the other modules (delivered by their outboxes, at least once)
/// become <see cref="NotificationEvent"/>s with a stable key, so a redelivered event sends nothing twice.
/// </summary>
internal sealed class IntegrationEventTranslator(INotificationEventPublisher publisher, NotificationContext context, IBookingDirectory bookings) :
    IDomainEventHandler<BookingStatusChangedIntegrationEvent>,
    IDomainEventHandler<BookingExtendedIntegrationEvent>,
    IDomainEventHandler<BookingVehicleChangedIntegrationEvent>,
    IDomainEventHandler<ContractToSignIntegrationEvent>,
    IDomainEventHandler<VehicleInspectedIntegrationEvent>,
    IDomainEventHandler<DamageCaseOpenedIntegrationEvent>,
    IDomainEventHandler<DamageCaseEstimatedIntegrationEvent>,
    IDomainEventHandler<InvoiceIssuedIntegrationEvent>,
    IDomainEventHandler<DepositReleasedIntegrationEvent>,
    IDomainEventHandler<MaintenanceAlertIntegrationEvent>,
    IDomainEventHandler<WorkOrderClosedIntegrationEvent>
{
    /// <summary>Booking status → topics (a paid booking tells the client and asks the operators to confirm).</summary>
    internal static IReadOnlyList<string> TopicsForStatus(string toStatus) => toStatus switch
    {
        "Held" => [NotificationTopics.BookingHeld],
        "PendingConfirmation" => [NotificationTopics.BookingPaid, NotificationTopics.BookingToConfirm],
        "Confirmed" => [NotificationTopics.BookingConfirmed],
        "Rejected" => [NotificationTopics.BookingRejected],
        "Cancelled" => [NotificationTopics.BookingCancelled],
        "NoShow" => [NotificationTopics.BookingNoShow],
        "Expired" => [NotificationTopics.BookingExpired],
        _ => []
    };

    public async Task HandleAsync(BookingStatusChangedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var topics = TopicsForStatus(e.ToStatus);
        if (topics.Count == 0) return;

        var data = await context.BookingDataAsync(e.BookingId, e.PartnerId, e.CustomerId, e.VehicleId, e.PickupAt, e.ReturnAt, cancellationToken);
        data["Total"] = NotificationContext.Money(e.TotalPrice);
        data["Currency"] = e.Currency;
        data["Reason"] = e.Reason ?? string.Empty;
        foreach (var topic in topics)
        {
            await publisher.PublishAsync(new NotificationEvent(topic, $"booking:{e.BookingId:N}:{e.ToStatus}", e.OccurredOnUtc, data)
            {
                PartnerId = e.PartnerId, CustomerId = e.CustomerId, BookingId = e.BookingId, VehicleId = e.VehicleId
            }, cancellationToken);
        }
    }

    public async Task HandleAsync(BookingExtendedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        if (await bookings.GetBookingAsync(e.BookingId, cancellationToken) is not { } booking) return;
        var data = await context.BookingDataAsync(booking.BookingId, booking.PartnerId, booking.CustomerId, booking.VehicleId, booking.PickupAt, e.NewReturnAt, cancellationToken);
        data["Total"] = NotificationContext.Money(e.NewTotal);
        data["Currency"] = e.Currency;
        await publisher.PublishAsync(new NotificationEvent(NotificationTopics.BookingExtended, $"extended:{e.BookingId:N}:{e.NewReturnAt.Ticks}:{e.IsReverted}", e.OccurredOnUtc, data)
        {
            PartnerId = booking.PartnerId, CustomerId = booking.CustomerId, BookingId = booking.BookingId, VehicleId = booking.VehicleId
        }, cancellationToken);
    }

    public async Task HandleAsync(BookingVehicleChangedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        if (await bookings.GetBookingAsync(e.BookingId, cancellationToken) is not { } booking) return;
        var data = await context.BookingDataAsync(booking.BookingId, booking.PartnerId, booking.CustomerId, e.NewVehicleId, booking.PickupAt, booking.ReturnAt, cancellationToken);
        await publisher.PublishAsync(new NotificationEvent(NotificationTopics.VehicleReassigned, $"reassigned:{e.BookingId:N}:{e.NewVehicleId:N}:{e.OccurredOnUtc.Ticks}", e.OccurredOnUtc, data)
        {
            PartnerId = booking.PartnerId, CustomerId = booking.CustomerId, BookingId = booking.BookingId, VehicleId = e.NewVehicleId
        }, cancellationToken);
    }

    public async Task HandleAsync(ContractToSignIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, string>
        {
            ["Document"] = e.DocumentNumber,
            ["Booking"] = NotificationContext.ShortId(e.BookingId),
            ["Company"] = await context.CompanyAsync(e.PartnerId, cancellationToken)
        };
        await publisher.PublishAsync(new NotificationEvent(NotificationTopics.ContractToSign, $"to-sign:{e.ContractId:N}:{e.AddendumId:N}", e.OccurredOnUtc, data)
        {
            PartnerId = e.PartnerId, CustomerId = e.CustomerId, BookingId = e.BookingId
        }, cancellationToken);
    }

    public async Task HandleAsync(VehicleInspectedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        if (e.Kind != InspectionKind.Return || e.NewDamageCount == 0) return;
        var booking = e.BookingId is { } bookingId ? await bookings.GetBookingAsync(bookingId, cancellationToken) : null;
        var data = new Dictionary<string, string>
        {
            ["Vehicle"] = await context.VehicleAsync(e.VehicleId, cancellationToken),
            ["Count"] = e.NewDamageCount.ToString(CultureInfo.InvariantCulture),
            ["HasSevere"] = e.HasSevereDamage ? "true" : "false",
            ["Booking"] = e.BookingId is { } id ? NotificationContext.ShortId(id) : string.Empty
        };
        await publisher.PublishAsync(new NotificationEvent(NotificationTopics.NewDamage, $"inspection:{e.InspectionId:N}", e.OccurredOnUtc, data)
        {
            PartnerId = booking?.PartnerId, BookingId = e.BookingId, VehicleId = e.VehicleId, CustomerId = booking?.CustomerId
        }, cancellationToken);
    }

    public async Task HandleAsync(DamageCaseOpenedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, string>
        {
            ["Vehicle"] = await context.VehicleAsync(e.VehicleId, cancellationToken),
            ["Description"] = e.Description,
            ["Severity"] = e.Severity.ToString(CultureInfo.InvariantCulture),
            ["Amount"] = NotificationContext.Money(e.SuggestedCost),
            ["Currency"] = e.Currency,
            ["IsLate"] = e.IsLate ? "true" : "false"
        };
        await publisher.PublishAsync(new NotificationEvent(NotificationTopics.DamageCaseOpened, $"damage-case:{e.DamageCaseId:N}:opened", e.OccurredOnUtc, data)
        {
            PartnerId = e.PartnerId, VehicleId = e.VehicleId, BookingId = e.BookingId
        }, cancellationToken);
    }

    public async Task HandleAsync(DamageCaseEstimatedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, string>
        {
            ["Vehicle"] = await context.VehicleAsync(e.VehicleId, cancellationToken),
            ["Description"] = e.Description,
            ["Amount"] = NotificationContext.Money(e.EstimatedCost),
            ["Currency"] = e.Currency
        };
        await publisher.PublishAsync(new NotificationEvent(NotificationTopics.DamageCaseEstimated, $"damage-case:{e.DamageCaseId:N}:estimated:{e.OccurredOnUtc.Ticks}", e.OccurredOnUtc, data)
        {
            PartnerId = e.PartnerId, VehicleId = e.VehicleId
        }, cancellationToken);
    }

    public async Task HandleAsync(InvoiceIssuedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, string>
        {
            ["Number"] = e.Number,
            ["InvoiceType"] = e.Type,
            ["Total"] = NotificationContext.Money(e.TotalGross),
            ["Currency"] = e.Currency,
            ["Company"] = await context.CompanyAsync(e.PartnerId, cancellationToken)
        };
        await publisher.PublishAsync(new NotificationEvent(NotificationTopics.InvoiceIssued, $"invoice:{e.InvoiceId:N}", e.OccurredOnUtc, data)
        {
            PartnerId = e.PartnerId, CustomerId = e.CustomerId, BookingId = e.BookingId, FallbackEmail = e.BuyerEmail
        }, cancellationToken);
    }

    public async Task HandleAsync(DepositReleasedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, string>
        {
            ["Booking"] = NotificationContext.ShortId(e.BookingId),
            ["Amount"] = NotificationContext.Money(e.Released),
            ["Captured"] = NotificationContext.Money(e.Captured),
            ["Currency"] = e.Currency
        };
        await publisher.PublishAsync(new NotificationEvent(NotificationTopics.DepositReleased, $"deposit:{e.DepositId:N}:released", e.OccurredOnUtc, data)
        {
            PartnerId = e.PartnerId, CustomerId = e.CustomerId, BookingId = e.BookingId
        }, cancellationToken);
    }

    public async Task HandleAsync(MaintenanceAlertIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var topic = e.Kind == "DocumentExpiry" ? NotificationTopics.DocumentExpiring : NotificationTopics.ServiceDue;
        var data = new Dictionary<string, string>(e.Data);
        if (!data.ContainsKey("Vehicle")) data["Vehicle"] = await context.VehicleAsync(e.VehicleId, cancellationToken);
        await publisher.PublishAsync(new NotificationEvent(topic, $"alert:{e.AlertId:N}", e.OccurredOnUtc, data)
        {
            PartnerId = e.PartnerId, VehicleId = e.VehicleId, IsCritical = e.IsCritical
        }, cancellationToken);
    }

    public async Task HandleAsync(WorkOrderClosedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, string>
        {
            ["Number"] = e.Number,
            ["Title"] = e.Title,
            ["Vehicle"] = await context.VehicleAsync(e.VehicleId, cancellationToken),
            ["Total"] = NotificationContext.Money(e.TotalCost),
            ["Currency"] = e.Currency
        };
        await publisher.PublishAsync(new NotificationEvent(NotificationTopics.WorkOrderClosed, $"work-order:{e.WorkOrderId:N}:closed", e.OccurredOnUtc, data)
        {
            PartnerId = e.PartnerId, VehicleId = e.VehicleId
        }, cancellationToken);
    }
}
