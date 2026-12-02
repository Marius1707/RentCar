namespace RentCar.Modules.Reporting.Domain.ReadModel;

/// <summary>Booking statuses as Booking publishes them (strings: Reporting does not reference Booking's enum).</summary>
public static class BookingStatusNames
{
    public const string Draft = "Draft";
    public const string Held = "Held";
    public const string PendingConfirmation = "PendingConfirmation";
    public const string Confirmed = "Confirmed";
    public const string Active = "Active";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string Rejected = "Rejected";
    public const string NoShow = "NoShow";
    public const string Expired = "Expired";

    public static readonly IReadOnlySet<string> Closed = new HashSet<string> { Completed, Cancelled, Rejected, NoShow, Expired };

    /// <summary>The vehicle is committed to the client (occupancy).</summary>
    public static readonly IReadOnlySet<string> Occupying = new HashSet<string> { Confirmed, Active, Completed };

    /// <summary>Never paid: not a real booking for the cancellation / no-show rates.</summary>
    public static readonly IReadOnlySet<string> Unpaid = new HashSet<string> { Draft, Held, Expired };
}

/// <summary>An extra of a booking: how many and how much it brought (amount known once the rental is completed).</summary>
public sealed record BookingExtraFact(string Type, int Quantity, decimal Amount);

/// <summary>
/// Read model of a booking (projection of Booking's integration events, or of a snapshot when rebuilt).
/// Every Apply method SETS values taken from the event — applying the same event twice changes nothing (at-least-once delivery).
/// </summary>
public sealed class BookingFact
{
    public const string OtherExtra = "Other";

    private BookingFact()
    {
        // EF Core
    }

    public Guid Id { get; private set; }

    public Guid PartnerId { get; private set; }

    public Guid CustomerId { get; private set; }

    public Guid VehicleId { get; private set; }

    public VehicleClass? VehicleClass { get; private set; }

    public Guid? PickupLocationId { get; private set; }

    public Guid? ReturnLocationId { get; private set; }

    public DateTime PickupAt { get; private set; }

    public DateTime ReturnAt { get; private set; }

    public string Status { get; private set; } = BookingStatusNames.Draft;

    public DateTime StatusChangedAt { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? ConfirmedAt { get; private set; }

    public DateTime? StartedAt { get; private set; }

    /// <summary>Completed / cancelled / rejected / no-show / expired: the moment the revenue (or the penalty) is recognised.</summary>
    public DateTime? ClosedAt { get; private set; }

    public string Currency { get; private set; } = "MDL";

    /// <summary>Rental price (extras included, extensions included).</summary>
    public decimal TotalPrice { get; private set; }

    public decimal PaidAmount { get; private set; }

    public decimal RefundedAmount { get; private set; }

    /// <summary>Sum of the Extra price lines (set when the rental is completed).</summary>
    public decimal ExtrasAmount { get; private set; }

    /// <summary>After-return fees other than damages (fuel, km, late return, cleaning, fines).</summary>
    public decimal FeesAmount { get; private set; }

    /// <summary>Damage fees charged at the return (approved damage cases).</summary>
    public decimal DamageFeesAmount { get; private set; }

    /// <summary>Cancellation or no-show penalty kept.</summary>
    public decimal PenaltyAmount { get; private set; }

    public List<BookingExtraFact> Extras { get; private set; } = [];

    public bool IsClosed => BookingStatusNames.Closed.Contains(Status);

    public static BookingFact Create(Guid bookingId, Guid partnerId, Guid customerId, Guid vehicleId, DateTime occurredOnUtc) => new()
    {
        Id = bookingId,
        PartnerId = partnerId,
        CustomerId = customerId,
        VehicleId = vehicleId,
        CreatedAt = occurredOnUtc,
        StatusChangedAt = DateTime.MinValue
    };

    /// <returns>False for a repeated (or older) event: nothing changed.</returns>
    public bool ApplyStatus(BookingStatusChangedIntegrationEvent e)
    {
        var duplicate = e.OccurredOnUtc == StatusChangedAt && e.ToStatus == Status;
        if (duplicate || e.OccurredOnUtc < StatusChangedAt)
        {
            return false;
        }

        CreatedAt = e.OccurredOnUtc < CreatedAt ? e.OccurredOnUtc : CreatedAt;
        Status = e.ToStatus;
        StatusChangedAt = e.OccurredOnUtc;
        VehicleId = e.VehicleId;
        PickupAt = e.PickupAt;
        ReturnAt = e.ReturnAt;
        TotalPrice = e.TotalPrice;
        Currency = e.Currency;
        PaidAmount = e.PaidAmount;
        RefundedAmount = e.RefundedAmount;
        if (Enum.TryParse<VehicleClass>(e.VehicleClass, out var vehicleClass)) VehicleClass = vehicleClass;
        PickupLocationId = e.PickupLocationId ?? PickupLocationId;
        ReturnLocationId = e.ReturnLocationId ?? ReturnLocationId;

        switch (e.ToStatus)
        {
            case BookingStatusNames.Confirmed:
                ConfirmedAt = e.OccurredOnUtc;
                break;
            case BookingStatusNames.PendingConfirmation when e.FromStatus == BookingStatusNames.Confirmed:
                ConfirmedAt = null; // confirmation undone
                break;
            case BookingStatusNames.Active:
                StartedAt = e.OccurredOnUtc;
                break;
        }

        ClosedAt = IsClosed ? e.OccurredOnUtc : null;
        return true;
    }

    public bool ApplyConfirmed(BookingConfirmedIntegrationEvent e)
    {
        var before = Signature();
        PickupLocationId = e.PickupLocationId;
        ReturnLocationId = e.ReturnLocationId;
        Currency = e.Currency;
        MergeExtras(e.Extras, lines: null);
        return before != Signature();
    }

    public bool ApplyCompleted(BookingRentalCompletedIntegrationEvent e)
    {
        var before = Signature();
        var lines = e.PriceLines ?? [];
        var fees = e.Fees ?? [];
        ExtrasAmount = lines.Where(l => l.Kind == "Extra").Sum(l => l.Amount);
        DamageFeesAmount = fees.Where(f => f.Kind == "Damage").Sum(f => f.Amount);
        FeesAmount = fees.Where(f => f.Kind != "Damage").Sum(f => f.Amount);
        if (e.RentalTotal > 0) TotalPrice = e.RentalTotal;
        MergeExtras(selections: null, lines);
        return before != Signature();
    }

    public bool ApplyPenalty(BookingPenaltyChargedIntegrationEvent e)
    {
        var changed = PenaltyAmount != e.Amount;
        PenaltyAmount = e.Amount;
        return changed;
    }

    public bool ApplyExtended(BookingExtendedIntegrationEvent e)
    {
        var changed = ReturnAt != e.NewReturnAt || TotalPrice != e.NewTotal;
        ReturnAt = e.NewReturnAt;
        TotalPrice = e.NewTotal;
        return changed;
    }

    public bool ApplyVehicleChanged(BookingVehicleChangedIntegrationEvent e)
    {
        var changed = VehicleId != e.NewVehicleId;
        VehicleId = e.NewVehicleId;
        return changed;
    }

    public static BookingFact FromSnapshot(BookingSnapshot s)
    {
        var fact = new BookingFact
        {
            Id = s.BookingId,
            PartnerId = s.PartnerId,
            CustomerId = s.CustomerId,
            VehicleId = s.VehicleId,
            VehicleClass = s.VehicleClass,
            PickupLocationId = s.PickupLocationId,
            ReturnLocationId = s.ReturnLocationId,
            PickupAt = s.PickupAt,
            ReturnAt = s.ReturnAt,
            Status = s.Status,
            StatusChangedAt = s.StatusChangedAt,
            CreatedAt = s.CreatedAt,
            ConfirmedAt = s.ConfirmedAt,
            StartedAt = s.StartedAt,
            ClosedAt = BookingStatusNames.Closed.Contains(s.Status) ? s.ClosedAt ?? s.StatusChangedAt : null,
            Currency = s.Currency,
            TotalPrice = s.TotalPrice,
            PaidAmount = s.PaidAmount,
            RefundedAmount = s.RefundedAmount,
            PenaltyAmount = s.Charges.Where(c => c.Kind is "CancellationPenalty" or "NoShowPenalty").Sum(c => c.Amount),
            DamageFeesAmount = s.Charges.Where(c => c.Kind == "Damage").Sum(c => c.Amount),
            FeesAmount = s.Charges.Where(c => c.Kind is not ("CancellationPenalty" or "NoShowPenalty" or "Damage")).Sum(c => c.Amount),
            ExtrasAmount = s.PriceLines.Where(l => l.Kind == "Extra").Sum(l => l.Amount)
        };
        fact.MergeExtras(s.Extras, s.PriceLines);
        return fact;
    }

    /// <summary>Quantities come from the client's selection, amounts from the Extra price lines (by their code).</summary>
    private void MergeExtras(IReadOnlyList<RentalExtraSelection>? selections, IReadOnlyList<BookingLine>? lines)
    {
        var quantities = selections is null
            ? Extras.ToDictionary(x => x.Type, x => x.Quantity)
            : selections.GroupBy(x => x.Type.ToString()).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var amounts = lines is null
            ? Extras.ToDictionary(x => x.Type, x => x.Amount)
            : lines.Where(l => l.Kind == "Extra").GroupBy(l => l.Code ?? OtherExtra).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));

        Extras = quantities.Keys.Union(amounts.Keys)
            .OrderBy(type => type, StringComparer.Ordinal)
            .Select(type => new BookingExtraFact(
                type,
                quantities.GetValueOrDefault(type, type == OtherExtra ? 0 : 1),
                amounts.GetValueOrDefault(type)))
            .ToList();
    }

    private string Signature() =>
        $"{PickupLocationId}|{ReturnLocationId}|{Currency}|{TotalPrice}|{ExtrasAmount}|{FeesAmount}|{DamageFeesAmount}|" +
        string.Join(";", Extras.Select(x => $"{x.Type}:{x.Quantity}:{x.Amount}"));
}
