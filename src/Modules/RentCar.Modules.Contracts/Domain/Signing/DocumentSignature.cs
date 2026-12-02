using RentCar.Shared.Domain;

namespace RentCar.Modules.Contracts.Domain.Signing;

/// <summary>
/// A signature of a document of another module (e.g. an inspection report), recorded by the Contracts signing
/// mechanism: when, from where, on which content hash; drawn signatures keep the PNG in file storage.
/// </summary>
public sealed class DocumentSignature : AggregateRoot
{
    private DocumentSignature()
    {
        // EF Core
    }

    private DocumentSignature(string documentType, Guid documentId, DocumentSignatureMethod method, string signerName, Guid? signerUserId,
        Guid? recordedBy, string contentHash, DateTime signedAt, string? ipAddress, string? userAgent)
    {
        DocumentType = documentType;
        DocumentId = documentId;
        Method = method;
        SignerName = signerName;
        SignerUserId = signerUserId;
        RecordedBy = recordedBy;
        ContentHash = contentHash;
        SignedAt = signedAt;
        IpAddress = ipAddress is { Length: > 64 } ? ipAddress[..64] : ipAddress;
        UserAgent = userAgent is { Length: > 300 } ? userAgent[..300] : userAgent;
    }

    public string DocumentType { get; private set; } = null!;

    public Guid DocumentId { get; private set; }

    public DocumentSignatureMethod Method { get; private set; }

    public string SignerName { get; private set; } = null!;

    public Guid? SignerUserId { get; private set; }

    public Guid? RecordedBy { get; private set; }

    public string ContentHash { get; private set; } = null!;

    public DateTime SignedAt { get; private set; }

    public string? IpAddress { get; private set; }

    public string? UserAgent { get; private set; }

    public Guid? OtpChallengeId { get; private set; }

    public string? ImageKey { get; private set; }

    public string? ImageSha256 { get; private set; }

    public static DocumentSignature ByOtp(DocumentToSign document, string signerName, Guid? signerUserId, Guid challengeId, SigningOrigin origin, DateTime signedAt) =>
        new(document.DocumentType, document.DocumentId, DocumentSignatureMethod.Otp, signerName, signerUserId, origin.RecordedBy, document.ContentHash,
            signedAt, origin.IpAddress, origin.UserAgent)
        {
            OtpChallengeId = challengeId
        };

    public static DocumentSignature Handwritten(DocumentToSign document, DocumentSigner signer, string imageKey, string imageSha256, SigningOrigin origin, DateTime signedAt) =>
        new(document.DocumentType, document.DocumentId, DocumentSignatureMethod.Handwritten, signer.FullName, signer.UserId, origin.RecordedBy, document.ContentHash,
            signedAt, origin.IpAddress, origin.UserAgent)
        {
            ImageKey = imageKey,
            ImageSha256 = imageSha256
        };

    public DocumentSignatureInfo ToInfo() => new(Id, Method, SignerName, ContentHash, SignedAt, IpAddress, UserAgent, ImageKey, ImageSha256);
}
