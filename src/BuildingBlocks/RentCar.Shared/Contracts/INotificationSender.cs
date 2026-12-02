using RentCar.Shared.Results;

namespace RentCar.Shared.Contracts;

public enum NotificationChannel
{
    Email,
    Sms,

    /// <summary>In the application (stored, pushed in real time).</summary>
    InApp
}

public sealed record NotificationAttachment(string FileName, string ContentType, byte[] Content);

/// <param name="Destination">E-mail address or phone number, depending on <paramref name="Channel"/> (ignored for InApp).</param>
/// <param name="Topic">Kind of message (<see cref="NotificationTopics"/>); <see cref="NotificationTopics.Otp"/> bodies are not kept in the log.</param>
/// <param name="IdempotencyKey">Same key → sent once (e.g. a message sent from an event handler that may run twice).</param>
public sealed record NotificationMessage(
    NotificationChannel Channel,
    string Destination,
    string Subject,
    string Body,
    Guid? RecipientUserId = null,
    IReadOnlyList<NotificationAttachment>? Attachments = null,
    string Topic = NotificationTopics.Direct,
    string? IdempotencyKey = null);

/// <summary>
/// Sends one message to one person on one channel (e-mail, SMS, in-app) — for messages another module composes itself
/// (OTP codes, the signed contract PDF …). Implemented by Notifications: logged, retried on failure, sent once per key.
/// Messages triggered by events (booking confirmed, damage case, invoice …) are composed by Notifications' observers.
/// </summary>
public interface INotificationSender
{
    Task<Result> SendAsync(NotificationMessage message, CancellationToken cancellationToken = default);
}

/// <summary>Kinds of notifications (template keys, user preferences).</summary>
public static class NotificationTopics
{
    public const string Direct = "Direct";
    public const string Otp = "Otp";
    public const string ContractSigned = "ContractSigned";
    public const string BookingNotReassigned = "BookingNotReassigned";
    public const string WeeklyReport = "WeeklyReport";

    public const string BookingHeld = "BookingHeld";
    public const string BookingPaid = "BookingPaid";
    public const string BookingToConfirm = "BookingToConfirm";
    public const string BookingConfirmed = "BookingConfirmed";
    public const string BookingRejected = "BookingRejected";
    public const string BookingCancelled = "BookingCancelled";
    public const string BookingNoShow = "BookingNoShow";
    public const string BookingExpired = "BookingExpired";
    public const string BookingExtended = "BookingExtended";
    public const string VehicleReassigned = "VehicleReassigned";
    public const string ContractToSign = "ContractToSign";
    public const string NewDamage = "NewDamage";
    public const string DamageCaseOpened = "DamageCaseOpened";
    public const string DamageCaseEstimated = "DamageCaseEstimated";
    public const string InvoiceIssued = "InvoiceIssued";
    public const string DepositReleased = "DepositReleased";
    public const string DocumentExpiring = "DocumentExpiring";
    public const string ServiceDue = "ServiceDue";
    public const string WorkOrderClosed = "WorkOrderClosed";
    public const string PickupReminder24h = "PickupReminder24h";
    public const string PickupReminder2h = "PickupReminder2h";
    public const string LateReturn = "LateReturn";
}

/// <summary>A user as a notification recipient. Implemented by Identity.</summary>
/// <param name="Language">"ro", "ru" or "en".</param>
public sealed record UserContact(Guid UserId, string FullName, string Email, string? Phone, string Language, string Role, Guid? PartnerId, bool IsActive);

public interface IUserContactDirectory
{
    Task<UserContact?> GetAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Active staff: operators / mechanics of the company, and admins (whatever the company).</summary>
    Task<IReadOnlyList<UserContact>> ListStaffAsync(Guid? partnerId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);
}
