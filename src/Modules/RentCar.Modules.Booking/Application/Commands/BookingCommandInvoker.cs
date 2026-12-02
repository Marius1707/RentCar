using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Application.Commands;

/// <summary>Creates commands, and re-creates an executed one from its audit entry so it can be undone.</summary>
public sealed class BookingCommandFactory(BookingCommandDependencies deps)
{
    public IBookingCommand Confirm(Guid bookingId) => new ConfirmBookingCommand(bookingId, deps);

    public IBookingCommand Reject(Guid bookingId, ReasonRequest request) => new RejectBookingCommand(bookingId, request, deps);

    public IBookingCommand Cancel(Guid bookingId, ReasonRequest request) => new CancelBookingCommand(bookingId, request, deps);

    public IBookingCommand MarkNoShow(Guid bookingId) => new MarkNoShowCommand(bookingId, deps);

    public IBookingCommand Extend(Guid bookingId, ExtendBookingRequest request) => new ExtendBookingCommand(bookingId, request, deps);

    public IBookingCommand Reassign(Guid bookingId, ReassignVehicleRequest request) => new ReassignVehicleCommand(bookingId, request, deps);

    public IBookingCommand? Restore(BookingAuditEntry entry) => entry.Action switch
    {
        ConfirmBookingCommand.CommandName => new ConfirmBookingCommand(entry.BookingId, deps),
        ExtendBookingCommand.CommandName => ExtendBookingCommand.Restore(entry, deps),
        ReassignVehicleCommand.CommandName => ReassignVehicleCommand.Restore(entry, deps),
        _ => null
    };
}

public interface IBookingCommandInvoker
{
    Task<Result<Booking>> ExecuteAsync(IBookingCommand command, CancellationToken cancellationToken = default);

    /// <summary>Undoes the last successful action on the booking, if that action supports undo.</summary>
    Task<Result<Booking>> UndoLastAsync(Guid bookingId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Invoker of the Command pattern: runs a command on the booking and writes the audit entry
/// (who, what, when, parameters, undo state) in the same unit of work. Failed executions are audited too.
/// </summary>
public sealed class BookingCommandInvoker(
    IBookingRepository repository,
    BookingCommandFactory factory,
    BookingCommandDependencies deps) : IBookingCommandInvoker
{
    public async Task<Result<Booking>> ExecuteAsync(IBookingCommand command, CancellationToken cancellationToken = default)
    {
        var booking = await repository.GetAsync(command.BookingId, cancellationToken);
        if (booking is null)
        {
            return BookingErrors.NotFound(command.BookingId);
        }

        var result = await command.ExecuteAsync(booking, cancellationToken);

        repository.AddAudit(BookingAuditEntry.Create(
            booking, command.Name, AuditEntryKind.Execute, command.SerializeParameters(), command.SerializeUndoState(),
            command.SupportsUndo, deps.CurrentUser.UserId, deps.CurrentUser.Role?.ToString(), deps.UtcNow, result));

        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        return saved.IsFailure ? saved.Error : booking;
    }

    public async Task<Result<Booking>> UndoLastAsync(Guid bookingId, CancellationToken cancellationToken = default)
    {
        var booking = await repository.GetAsync(bookingId, cancellationToken);
        if (booking is null)
        {
            return BookingErrors.NotFound(bookingId);
        }

        var last = await repository.GetLastExecutionAsync(bookingId, cancellationToken);
        if (last is null || last.IsUndone)
        {
            return BookingErrors.NothingToUndo;
        }

        var command = last.SupportsUndo ? factory.Restore(last) : null;
        if (command is null)
        {
            return BookingErrors.CannotUndo(last.Action);
        }

        var result = await command.UndoAsync(booking, cancellationToken);
        if (result.IsSuccess)
        {
            last.MarkUndone(deps.CurrentUser.UserId, deps.UtcNow);
        }

        repository.AddAudit(BookingAuditEntry.Create(
            booking, last.Action, AuditEntryKind.Undo, last.Parameters, undoState: null, supportsUndo: false,
            deps.CurrentUser.UserId, deps.CurrentUser.Role?.ToString(), deps.UtcNow, result));

        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        return saved.IsFailure ? saved.Error : booking;
    }
}
