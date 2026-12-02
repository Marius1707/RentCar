using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using RentCar.Modules.Reporting.Domain.ReadModel;
using RentCar.Shared.Events;
using RentCar.Shared.Time;

namespace RentCar.Modules.Reporting.Application.Projections;

/// <summary>
/// Versions of the cached figures. A relevant event bumps the version of its company (and of the global view), so the
/// caching proxy stops using what it cached before — earlier than the cache's expiry. Registered once per application (DI).
/// </summary>
internal interface IReportCacheInvalidator
{
    void Invalidate(Guid partnerId);

    /// <summary>Everything (rebuild).</summary>
    void InvalidateAll();

    /// <summary>Part of the cache key: changes whenever the figures of the scope may have changed.</summary>
    string VersionOf(Guid? partnerId);
}

internal sealed class ReportCacheGenerations : IReportCacheInvalidator
{
    private readonly ConcurrentDictionary<Guid, long> _partners = new();
    private long _global;
    private long _epoch;

    public void Invalidate(Guid partnerId)
    {
        _partners.AddOrUpdate(partnerId, 1, (_, version) => version + 1);
        Interlocked.Increment(ref _global); // the global (admin) figures include every company
    }

    public void InvalidateAll() => Interlocked.Increment(ref _epoch);

    public string VersionOf(Guid? partnerId) =>
        $"{Interlocked.Read(ref _epoch)}.{(partnerId is { } id ? _partners.GetValueOrDefault(id) : Interlocked.Read(ref _global))}";
}

/// <summary>
/// Builds Reporting's read model from the other modules' integration events (delivered by their outboxes, at least once).
/// Every handler is idempotent: rows are keyed by the owner's id and events SET values, so a repeated event changes nothing
/// (and does not invalidate the cache). A changed row invalidates the cached dashboard of its company.
/// </summary>
internal sealed class ReportingProjector(
    IReportingStore store,
    IReportCacheInvalidator cache,
    IFleetDirectory fleet,
    ILogger<ReportingProjector> logger) :
    IDomainEventHandler<BookingStatusChangedIntegrationEvent>,
    IDomainEventHandler<BookingConfirmedIntegrationEvent>,
    IDomainEventHandler<BookingRentalCompletedIntegrationEvent>,
    IDomainEventHandler<BookingPenaltyChargedIntegrationEvent>,
    IDomainEventHandler<BookingExtendedIntegrationEvent>,
    IDomainEventHandler<BookingVehicleChangedIntegrationEvent>,
    IDomainEventHandler<VehicleDetailsChangedIntegrationEvent>,
    IDomainEventHandler<VehicleStatusChangedIntegrationEvent>,
    IDomainEventHandler<VehicleDocumentAddedIntegrationEvent>,
    IDomainEventHandler<PaymentSettledIntegrationEvent>,
    IDomainEventHandler<RefundSettledIntegrationEvent>,
    IDomainEventHandler<DepositReleasedIntegrationEvent>,
    IDomainEventHandler<InvoiceIssuedIntegrationEvent>,
    IDomainEventHandler<DamageCaseOpenedIntegrationEvent>,
    IDomainEventHandler<DamageCaseEstimatedIntegrationEvent>,
    IDomainEventHandler<DamageCaseApprovedIntegrationEvent>,
    IDomainEventHandler<DamageCaseClosedIntegrationEvent>,
    IDomainEventHandler<WorkOrderClosedIntegrationEvent>
{
    // ---------------- Booking ----------------

    public async Task HandleAsync(BookingStatusChangedIntegrationEvent e, CancellationToken ct = default)
    {
        var booking = await BookingAsync(e.BookingId, ct) ?? Added(BookingFact.Create(e.BookingId, e.PartnerId, e.CustomerId, e.VehicleId, e.OccurredOnUtc));
        await CommitIf(booking.ApplyStatus(e), e.PartnerId, ct);
    }

    public async Task HandleAsync(BookingConfirmedIntegrationEvent e, CancellationToken ct = default)
    {
        var booking = await BookingAsync(e.BookingId, ct) ?? Added(BookingFact.Create(e.BookingId, e.PartnerId, e.CustomerId, e.VehicleId, e.OccurredOnUtc));
        await CommitIf(booking.ApplyConfirmed(e), e.PartnerId, ct);
    }

    public async Task HandleAsync(BookingRentalCompletedIntegrationEvent e, CancellationToken ct = default)
    {
        var booking = await BookingAsync(e.BookingId, ct);
        if (booking is null && e.PartnerId == Guid.Empty)
        {
            Skip(e, "unknown booking (old event without the company)");
            return;
        }

        booking ??= Added(BookingFact.Create(e.BookingId, e.PartnerId, e.CustomerId, e.VehicleId, e.OccurredOnUtc));
        await CommitIf(booking.ApplyCompleted(e), booking.PartnerId, ct);
    }

    public async Task HandleAsync(BookingPenaltyChargedIntegrationEvent e, CancellationToken ct = default)
    {
        var booking = await BookingAsync(e.BookingId, ct) ?? Added(BookingFact.Create(e.BookingId, e.PartnerId, e.CustomerId, Guid.Empty, e.OccurredOnUtc));
        await CommitIf(booking.ApplyPenalty(e), e.PartnerId, ct);
    }

    public async Task HandleAsync(BookingExtendedIntegrationEvent e, CancellationToken ct = default)
    {
        if (await BookingAsync(e.BookingId, ct) is not { } booking)
        {
            Skip(e, "unknown booking");
            return;
        }

        await CommitIf(booking.ApplyExtended(e), booking.PartnerId, ct);
    }

    public async Task HandleAsync(BookingVehicleChangedIntegrationEvent e, CancellationToken ct = default)
    {
        if (await BookingAsync(e.BookingId, ct) is not { } booking)
        {
            Skip(e, "unknown booking");
            return;
        }

        await CommitIf(booking.ApplyVehicleChanged(e), booking.PartnerId, ct);
    }

    // ---------------- Fleet ----------------

    public async Task HandleAsync(VehicleDetailsChangedIntegrationEvent e, CancellationToken ct = default)
    {
        var vehicle = await VehicleAsync(e.VehicleId, ct);
        var isNew = vehicle is null;
        vehicle ??= Added(VehicleFact.Create(e.VehicleId, e.PartnerId, e.OccurredOnUtc));
        await CommitIf(vehicle.ApplyDetails(e) || isNew, e.PartnerId, ct);
    }

    public async Task HandleAsync(VehicleStatusChangedIntegrationEvent e, CancellationToken ct = default)
    {
        var vehicle = await VehicleAsync(e.VehicleId, ct) ?? await VehicleFromFleetAsync(e.VehicleId, e.PartnerId, e.OccurredOnUtc, ct);
        var changed = vehicle.ApplyStatus(e.ToStatus, e.OccurredOnUtc);

        var known = await store.FirstOrDefaultAsync(store.StatusChanges.Where(c => c.VehicleId == e.VehicleId && c.OccurredAt == e.OccurredOnUtc && c.ToStatus == e.ToStatus), ct);
        if (known is null)
        {
            store.Add(VehicleStatusChange.From(e));
            changed = true;
        }

        await CommitIf(changed, e.PartnerId, ct);
    }

    public async Task HandleAsync(VehicleDocumentAddedIntegrationEvent e, CancellationToken ct = default)
    {
        var document = await store.FirstOrDefaultAsync(store.Documents.Where(d => d.VehicleId == e.VehicleId && d.Type == e.Type), ct);
        var changed = document is null;
        if (document is null) store.Add(DocumentFact.Create(e.VehicleId, e.PartnerId, e.Type, e.ValidFrom, e.ExpiresOn));
        else changed = document.Apply(e.ValidFrom, e.ExpiresOn);
        await CommitIf(changed, e.PartnerId, ct);
    }

    // ---------------- Payments ----------------

    public Task HandleAsync(PaymentSettledIntegrationEvent e, CancellationToken ct = default) =>
        AddCashOnce(CashMovement.Create(e.PaymentId, CashMovementKinds.Payment, e.BookingId, e.PartnerId, e.Amount, e.Currency, e.Method, e.OccurredOnUtc), ct);

    public Task HandleAsync(RefundSettledIntegrationEvent e, CancellationToken ct = default) =>
        AddCashOnce(CashMovement.Create(e.RefundId, CashMovementKinds.Refund, e.BookingId, e.PartnerId, e.Amount, e.Currency, null, e.OccurredOnUtc), ct);

    public Task HandleAsync(DepositReleasedIntegrationEvent e, CancellationToken ct = default) =>
        e.Captured <= 0
            ? Task.CompletedTask
            : AddCashOnce(CashMovement.Create(e.DepositId, CashMovementKinds.DepositCapture, e.BookingId, e.PartnerId, e.Captured, e.Currency, null, e.OccurredOnUtc), ct);

    public async Task HandleAsync(InvoiceIssuedIntegrationEvent e, CancellationToken ct = default)
    {
        if (await store.FirstOrDefaultAsync(store.Invoices.Where(i => i.Id == e.InvoiceId), ct) is not null) return;
        store.Add(InvoiceFact.Create(e.InvoiceId, e.PartnerId, e.BookingId, e.CustomerId, e.Number, e.Type, e.TotalGross, e.Currency, e.OccurredOnUtc));
        await CommitIf(true, e.PartnerId, ct);
    }

    // ---------------- Inspections ----------------

    public async Task HandleAsync(DamageCaseOpenedIntegrationEvent e, CancellationToken ct = default)
    {
        if (await DamageAsync(e.DamageCaseId, ct) is not null) return;

        var damage = Added(DamageFact.Open(e));
        if (damage.CustomerId is null && e.BookingId is { } bookingId && await BookingAsync(bookingId, ct) is { } booking)
        {
            damage.AttachCustomer(booking.CustomerId);
        }

        await CommitIf(true, e.PartnerId, ct);
    }

    public async Task HandleAsync(DamageCaseEstimatedIntegrationEvent e, CancellationToken ct = default)
    {
        if (await DamageAsync(e.DamageCaseId, ct) is not { } damage)
        {
            Skip(e, "unknown damage case");
            return;
        }

        await CommitIf(damage.ApplyEstimated(e), e.PartnerId, ct);
    }

    public async Task HandleAsync(DamageCaseApprovedIntegrationEvent e, CancellationToken ct = default)
    {
        if (await DamageAsync(e.DamageCaseId, ct) is not { } damage)
        {
            Skip(e, "unknown damage case");
            return;
        }

        await CommitIf(damage.ApplyApproved(e), e.PartnerId, ct);
    }

    public async Task HandleAsync(DamageCaseClosedIntegrationEvent e, CancellationToken ct = default)
    {
        if (await DamageAsync(e.DamageCaseId, ct) is not { } damage)
        {
            Skip(e, "unknown damage case");
            return;
        }

        await CommitIf(damage.ApplyClosed(e), e.PartnerId, ct);
    }

    // ---------------- Maintenance ----------------

    public async Task HandleAsync(WorkOrderClosedIntegrationEvent e, CancellationToken ct = default)
    {
        if (await store.FirstOrDefaultAsync(store.WorkOrders.Where(o => o.Id == e.WorkOrderId), ct) is not null) return;
        store.Add(WorkOrderFact.Create(e.WorkOrderId, e.PartnerId, e.VehicleId, e.Number, e.Kind, e.Title, e.TotalCost, e.Currency, e.OccurredOnUtc));
        await CommitIf(true, e.PartnerId, ct);
    }

    // ---------------- Helpers ----------------

    private Task<BookingFact?> BookingAsync(Guid id, CancellationToken ct) => store.FirstOrDefaultAsync(store.Bookings.Where(b => b.Id == id), ct);

    private Task<VehicleFact?> VehicleAsync(Guid id, CancellationToken ct) => store.FirstOrDefaultAsync(store.Vehicles.Where(v => v.Id == id), ct);

    private Task<DamageFact?> DamageAsync(Guid id, CancellationToken ct) => store.FirstOrDefaultAsync(store.Damages.Where(d => d.Id == id), ct);

    /// <summary>A vehicle registered before Reporting existed (and before a rebuild): its details from Fleet.</summary>
    private async Task<VehicleFact> VehicleFromFleetAsync(Guid vehicleId, Guid partnerId, DateTime occurredOnUtc, CancellationToken ct)
    {
        var vehicle = Added(VehicleFact.Create(vehicleId, partnerId, occurredOnUtc));
        if (await fleet.GetVehicleAsync(vehicleId, ct) is { } info)
        {
            vehicle.ApplyDetails(new VehicleDetailsChangedIntegrationEvent(vehicleId, partnerId, info.LocationId, info.Class, info.RegistrationNumber, info.Make, info.Model, false, occurredOnUtc));
        }

        return vehicle;
    }

    private async Task AddCashOnce(CashMovement movement, CancellationToken ct)
    {
        if (await store.FirstOrDefaultAsync(store.CashMovements.Where(c => c.Id == movement.Id), ct) is not null) return;
        store.Add(movement);
        await CommitIf(true, movement.PartnerId, ct);
    }

    private T Added<T>(T entity) where T : class
    {
        store.Add(entity);
        return entity;
    }

    private async Task CommitIf(bool changed, Guid partnerId, CancellationToken ct)
    {
        if (!changed) return;
        await store.SaveChangesAsync(ct);
        cache.Invalidate(partnerId);
    }

    private void Skip(object e, string reason) => logger.LogInformation("Reporting skipped {Event}: {Reason} (a rebuild picks it up).", e.GetType().Name, reason);
}

public sealed record RebuildResult(
    int Bookings,
    int Vehicles,
    int CashMovements,
    int Invoices,
    int DamageCases,
    int WorkOrders,
    int Documents,
    long DurationMs,
    DateTime RebuiltAtUtc);

/// <summary>
/// Rebuilds the read model from the owners' current data (Shared *ReportingSource interfaces): history from before the
/// events existed, or a fix after a projection bug. Replaces the projections in one transaction, then drops the cache.
/// </summary>
internal sealed class ProjectionRebuilder(
    IReportingStore store,
    IFleetReportingSource fleet,
    IBookingReportingSource bookings,
    IPaymentReportingSource payments,
    IDamageReportingSource damages,
    IMaintenanceReportingSource maintenance,
    IReportCacheInvalidator cache,
    IClock clock,
    ILogger<ProjectionRebuilder> logger)
{
    public async Task<RebuildResult> RebuildAsync(CancellationToken ct = default)
    {
        var watch = Stopwatch.StartNew();

        var bookingFacts = (await bookings.ListBookingsAsync(ct)).Select(BookingFact.FromSnapshot).ToList();
        var customers = bookingFacts.ToDictionary(b => b.Id, b => b.CustomerId);
        var damageFacts = (await damages.ListDamageCasesAsync(ct)).Select(DamageFact.FromSnapshot).ToList();
        foreach (var damage in damageFacts.Where(d => d.CustomerId is null && d.BookingId is not null))
        {
            if (customers.TryGetValue(damage.BookingId!.Value, out var customerId)) damage.AttachCustomer(customerId);
        }

        var snapshot = new ReadModelSnapshot(
            bookingFacts,
            (await fleet.ListVehiclesAsync(ct)).Select(VehicleFact.FromSnapshot).ToList(),
            (await payments.ListCashMovementsAsync(ct)).Select(CashMovement.FromSnapshot).ToList(),
            (await payments.ListInvoicesAsync(ct)).Select(InvoiceFact.FromSnapshot).ToList(),
            damageFacts,
            (await maintenance.ListClosedWorkOrdersAsync(ct)).Select(WorkOrderFact.FromSnapshot).ToList(),
            (await fleet.ListLatestDocumentsAsync(ct)).Select(d => DocumentFact.Create(d.VehicleId, d.PartnerId, d.Type, d.ValidFrom, d.ExpiresOn)).ToList());

        await store.ReplaceAllAsync(snapshot, ct);
        cache.InvalidateAll();

        var result = new RebuildResult(snapshot.Bookings.Count, snapshot.Vehicles.Count, snapshot.CashMovements.Count, snapshot.Invoices.Count,
            snapshot.Damages.Count, snapshot.WorkOrders.Count, snapshot.Documents.Count, watch.ElapsedMilliseconds, clock.UtcNow);
        logger.LogInformation("Reporting read model rebuilt: {@Result}", result);
        return result;
    }
}
