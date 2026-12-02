using RentCar.Shared.Results;

namespace RentCar.Modules.Identity.Domain.Admin;

/// <summary>One action of a platform Admin (global audit journal; written by the host's AdminAuditFilter). Append-only.</summary>
public sealed class AdminAuditEntry
{
    private AdminAuditEntry()
    {
        // EF Core
    }

    public static AdminAuditEntry Record(Guid? actorId, string action, string method, string path, int statusCode, string? details, string? correlationId, DateTime atUtc) => new()
    {
        Id = Guid.CreateVersion7(),
        ActorId = actorId,
        Action = Trim(action, 200)!,
        Method = Trim(method, 10)!,
        Path = Trim(path, 400)!,
        StatusCode = statusCode,
        Details = Trim(details, 4000),
        CorrelationId = Trim(correlationId, 64),
        AtUtc = atUtc
    };

    public Guid Id { get; private set; }

    public Guid? ActorId { get; private set; }

    /// <summary>Controller.Action, e.g. "Users.ResetTwoFactor".</summary>
    public string Action { get; private set; } = null!;

    public string Method { get; private set; } = null!;

    public string Path { get; private set; } = null!;

    public int StatusCode { get; private set; }

    public bool Succeeded => StatusCode is >= 200 and < 400;

    /// <summary>The arguments as JSON, without secrets.</summary>
    public string? Details { get; private set; }

    public string? CorrelationId { get; private set; }

    public DateTime AtUtc { get; private set; }

    private static string? Trim(string? value, int max) => value is { Length: > 0 } && value.Length > max ? value[..max] : value;
}

public enum PrivacyRequestKind
{
    /// <summary>Copy of the personal data (GDPR art. 15 / 20).</summary>
    Export,

    /// <summary>Erasure = anonymization (GDPR art. 17).</summary>
    Erasure
}

public enum PrivacyRequestStatus
{
    Completed,

    /// <summary>Refused by a business rule (e.g. an open booking); the reason is kept.</summary>
    Refused
}

/// <summary>
/// A GDPR request (export or erasure) and what happened to it: by the client itself or by an Admin on its behalf.
/// Only ids are kept — no name or e-mail — so the record survives the erasure without bringing the data back.
/// </summary>
public sealed class PrivacyRequest
{
    private PrivacyRequest()
    {
        // EF Core
    }

    public static PrivacyRequest Record(Guid subjectId, PrivacyRequestKind kind, Guid? requestedBy, PrivacyRequestStatus status, string? detail, DateTime atUtc) => new()
    {
        Id = Guid.CreateVersion7(),
        SubjectId = subjectId,
        Kind = kind,
        RequestedBy = requestedBy,
        ByAdmin = requestedBy is { } by && by != subjectId,
        Status = status,
        Detail = detail is { Length: > 500 } ? detail[..500] : detail,
        AtUtc = atUtc
    };

    public Guid Id { get; private set; }

    public Guid SubjectId { get; private set; }

    public PrivacyRequestKind Kind { get; private set; }

    public Guid? RequestedBy { get; private set; }

    /// <summary>Made by an Admin on the client's behalf (not by the client).</summary>
    public bool ByAdmin { get; private set; }

    public PrivacyRequestStatus Status { get; private set; }

    public string? Detail { get; private set; }

    public DateTime AtUtc { get; private set; }
}

public static class AdminErrors
{
    public static Error NotYourself => Error.Conflict("Identity.Admin.NotYourself", "An Admin cannot deactivate their own account or reset their own 2FA here.");

    public static Error AlreadyInactive => Error.Conflict("Identity.Admin.AlreadyInactive", "The account is already deactivated.");

    public static Error AlreadyActive => Error.Conflict("Identity.Admin.AlreadyActive", "The account is already active.");

    public static Error Anonymized => Error.Conflict("Identity.Admin.Anonymized", "The account was erased (anonymized) and cannot be reactivated.");

    public static Error TwoFactorNotEnabled => Error.Conflict("Identity.Admin.TwoFactorNotEnabled", "The user has no two-factor authentication to reset.");
}
