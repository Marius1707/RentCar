using RentCar.Shared.Domain;

namespace RentCar.Modules.Bookings.Domain;

public enum AuditEntryKind
{
    Execute,
    Undo
}

/// <summary>
/// Audit log of booking actions (spec §11, Command #14): who, what, when, with which parameters, and the
/// state needed to undo it. Written by the command invoker and the rental facade.
/// </summary>
public sealed class BookingAuditEntry : BaseEntity
{
    private BookingAuditEntry()
    {
        // EF Core
    }

    public Guid BookingId { get; private set; }

    public Guid PartnerId { get; private set; }

    public string Action { get; private set; } = null!;

    public AuditEntryKind Kind { get; private set; }

    /// <summary>JSON.</summary>
    public string Parameters { get; private set; } = "{}";

    /// <summary>JSON captured at execution, used to undo; null when the action cannot be undone.</summary>
    public string? UndoState { get; private set; }

    public bool SupportsUndo { get; private set; }

    public Guid? PerformedBy { get; private set; }

    public string? PerformedByRole { get; private set; }

    public DateTime PerformedAt { get; private set; }

    public bool Succeeded { get; private set; }

    public string? ErrorCode { get; private set; }

    public bool IsUndone { get; private set; }

    public DateTime? UndoneAt { get; private set; }

    public Guid? UndoneBy { get; private set; }

    public static BookingAuditEntry Create(
        Booking booking,
        string action,
        AuditEntryKind kind,
        string parameters,
        string? undoState,
        bool supportsUndo,
        Guid? performedBy,
        string? performedByRole,
        DateTime performedAt,
        Shared.Results.Result result) =>
        new()
        {
            BookingId = booking.Id,
            PartnerId = booking.PartnerId,
            Action = action,
            Kind = kind,
            Parameters = parameters,
            UndoState = result.IsSuccess ? undoState : null,
            SupportsUndo = supportsUndo && result.IsSuccess,
            PerformedBy = performedBy,
            PerformedByRole = performedByRole,
            PerformedAt = performedAt,
            Succeeded = result.IsSuccess,
            ErrorCode = result.IsFailure ? result.Error.Code : null
        };

    public void MarkUndone(Guid? by, DateTime at)
    {
        IsUndone = true;
        UndoneBy = by;
        UndoneAt = at;
    }
}
