namespace RentCar.Modules.Identity.Domain.Users;

/// <summary>Kinds of consent asked at registration (Law no. 133 / GDPR art. 7).</summary>
public enum ConsentType
{
    /// <summary>Terms and conditions of the platform (required).</summary>
    Terms,

    /// <summary>Processing of personal data for the rental (required).</summary>
    DataProcessing,

    /// <summary>Marketing messages (optional, can be withdrawn at any time).</summary>
    Marketing
}

/// <summary>One decision of the user about a consent: which text version, granted or withdrawn, when and from where. Append-only.</summary>
public sealed class ConsentRecord
{
    private ConsentRecord()
    {
        // EF Core
    }

    internal ConsentRecord(ConsentType type, string version, bool granted, DateTime recordedAt, string? ipAddress)
    {
        Id = Guid.CreateVersion7();
        Type = type;
        Version = version;
        Granted = granted;
        RecordedAt = recordedAt;
        IpAddress = ipAddress;
    }

    public Guid Id { get; private set; }

    public ConsentType Type { get; private set; }

    public string Version { get; private set; } = null!;

    public bool Granted { get; private set; }

    public DateTime RecordedAt { get; private set; }

    public string? IpAddress { get; private set; }

    internal void ForgetIp() => IpAddress = null;
}

public enum DocumentPhotoKind
{
    IdentityCard,
    DrivingLicense
}

/// <summary>A photo of an identity document (stored in IFileStorage). Deleted after the retention period.</summary>
public sealed class DocumentPhoto
{
    private DocumentPhoto()
    {
        // EF Core
    }

    internal DocumentPhoto(DocumentPhotoKind kind, string storageKey, string contentType, DateTime uploadedAt)
    {
        Id = Guid.CreateVersion7();
        Kind = kind;
        StorageKey = storageKey;
        ContentType = contentType;
        UploadedAt = uploadedAt;
    }

    public Guid Id { get; private set; }

    public DocumentPhotoKind Kind { get; private set; }

    public string StorageKey { get; private set; } = null!;

    public string ContentType { get; private set; } = null!;

    public DateTime UploadedAt { get; private set; }
}
