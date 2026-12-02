using System.Globalization;
using Microsoft.Extensions.Logging;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Building;
using RentCar.Shared.Events;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Contracts.Application;

/// <summary>
/// A change of the booking becomes an addendum: MEMENTO first (snapshot of the current version, kept by the
/// caretaker), then the addendum built by the director, then the contract moves to the new version.
/// </summary>
public sealed class ContractAmendmentService(
    IContractsRepository repository,
    ContractDirector director,
    IFleetDirectory fleet,
    IClock clock,
    ILogger<ContractAmendmentService> logger)
{
    public async Task<Result> ApplyReturnChangeAsync(BookingExtendedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        var reason = e.IsReverted
            ? $"Prelungire anulată: returnare la {clock.ToLocal(e.NewReturnAt).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}"
            : $"Prelungire până la {clock.ToLocal(e.NewReturnAt).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}";

        return await AmendAsync(e.BookingId, SourceKey("return", e.OccurredOnUtc), reason, (contract, key) =>
            Task.FromResult(director.BuildReturnChangeAddendum(
                new AddendumBuilder(), contract, e.NewReturnAt, e.PriceChange,
                e.Lines.Select(l => new ContractPriceLine(l.Kind, l.Description, l.Amount)), e.NewTotal, key, clock.TimeZone, clock.UtcNow)),
            cancellationToken);
    }

    public async Task<Result> ApplyVehicleChangeAsync(BookingVehicleChangedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        return await AmendAsync(e.BookingId, SourceKey("vehicle", e.OccurredOnUtc), "Schimbarea vehiculului", async (contract, key) =>
        {
            var vehicle = await fleet.GetVehicleAsync(e.NewVehicleId, cancellationToken)
                ?? throw new InvalidOperationException($"Vehicle '{e.NewVehicleId}' not found for the addendum.");
            return director.BuildVehicleChangeAddendum(new AddendumBuilder(), contract, ContractGenerator.Vehicle(vehicle), key, clock.TimeZone, clock.UtcNow);
        }, cancellationToken);
    }

    private async Task<Result> AmendAsync(
        Guid bookingId, string sourceKey, string reason, Func<RentalContract, string, Task<Result<PreparedAddendum>>> build, CancellationToken cancellationToken)
    {
        var contract = await repository.GetCurrentForBookingAsync(bookingId, cancellationToken);
        if (contract is null)
        {
            // e.g. a vehicle reassigned before the booking was confirmed: the contract will be generated with the new vehicle.
            logger.LogInformation("Booking {BookingId} has no contract yet; change {Source} needs no addendum", bookingId, sourceKey);
            return Result.Success();
        }

        if (contract.HasAddendumFrom(sourceKey))
        {
            return Result.Success(); // event delivered again
        }

        var prepared = await build(contract, sourceKey);
        if (prepared.IsFailure) return prepared.Error;

        // MEMENTO: the originator captures the current version, the caretaker keeps it.
        var history = await repository.GetHistoryAsync(contract.Id, cancellationToken);
        var kept = history.Save(contract.CreateMemento(reason, clock.UtcNow));
        if (kept.IsFailure) return kept;

        var amended = contract.Amend(prepared.Value, clock.UtcNow);
        if (amended.IsFailure) return amended;

        repository.AddVersions(history);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved;

        logger.LogInformation("Contract {Number}: addendum {Addendum} ({Kind}), version {Version}",
            contract.Number, prepared.Value.Addendum.Number, prepared.Value.Addendum.Kind, contract.CurrentVersion);
        return Result.Success();
    }

    private static string SourceKey(string kind, DateTime occurredOnUtc) => $"{kind}:{occurredOnUtc.Ticks}";
}

/// <summary>
/// Booking → Contracts, through Booking's outbox (at least once: every branch is idempotent). Business refusals
/// (e.g. closing a contract that was never activated) are logged; concurrency conflicts throw, so the outbox retries.
/// </summary>
public sealed class BookingEventsHandler(
    IContractsRepository repository,
    ContractGenerator generator,
    ContractAmendmentService amendments,
    IClock clock,
    ILogger<BookingEventsHandler> logger) :
    IDomainEventHandler<BookingConfirmedIntegrationEvent>,
    IDomainEventHandler<BookingWithdrawnIntegrationEvent>,
    IDomainEventHandler<BookingRentalStartedIntegrationEvent>,
    IDomainEventHandler<BookingRentalCompletedIntegrationEvent>,
    IDomainEventHandler<BookingExtendedIntegrationEvent>,
    IDomainEventHandler<BookingVehicleChangedIntegrationEvent>
{
    public async Task HandleAsync(BookingConfirmedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        Check(await generator.GenerateAsync(e, cancellationToken), "generate", e.BookingId);

    public Task HandleAsync(BookingWithdrawnIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ChangeAsync(e.BookingId, "void", c => c.Void(e.Reason, clock.UtcNow), cancellationToken);

    public Task HandleAsync(BookingRentalStartedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ChangeAsync(e.BookingId, "activate", c => c.Activate(clock.UtcNow), cancellationToken);

    public Task HandleAsync(BookingRentalCompletedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        ChangeAsync(e.BookingId, "close", c => c.Close(clock.UtcNow), cancellationToken);

    public async Task HandleAsync(BookingExtendedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        Check(await amendments.ApplyReturnChangeAsync(e, cancellationToken), "add the extension addendum to", e.BookingId);

    public async Task HandleAsync(BookingVehicleChangedIntegrationEvent e, CancellationToken cancellationToken = default) =>
        Check(await amendments.ApplyVehicleChangeAsync(e, cancellationToken), "add the vehicle-change addendum to", e.BookingId);

    private async Task ChangeAsync(Guid bookingId, string action, Func<RentalContract, Result> change, CancellationToken cancellationToken)
    {
        var contract = await repository.GetCurrentForBookingAsync(bookingId, cancellationToken);
        if (contract is null)
        {
            logger.LogInformation("Booking {BookingId} has no contract to {Action}", bookingId, action);
            return;
        }

        var changed = change(contract);
        Check(changed.IsSuccess ? await repository.SaveChangesAsync(cancellationToken) : changed, action, bookingId);
    }

    private void Check(Result result, string action, Guid bookingId)
    {
        if (result.IsSuccess) return;

        if (result.Error.Type == ErrorType.Conflict && result.Error.Code == "Contracts.Concurrency")
        {
            throw new InvalidOperationException($"Concurrent change while trying to {action} the contract of booking {bookingId}; retried by the outbox.");
        }

        logger.LogWarning("Could not {Action} the contract of booking {BookingId}: {Code} {Message}", action, bookingId, result.Error.Code, result.Error.Message);
    }
}
