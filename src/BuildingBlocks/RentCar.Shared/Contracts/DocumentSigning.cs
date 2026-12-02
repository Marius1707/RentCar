using RentCar.Shared.Results;

namespace RentCar.Shared.Contracts;

// Digital signing of any document of another module (e.g. an inspection report), with the mechanism of the Contracts
// module: OTP of 6 digits (validity, tries and request rate limit from Contracts:Otp) and drawn signature (PNG in IFileStorage).
// Implemented by Contracts; the caller keeps the returned signature on its own document.

public enum DocumentSignatureMethod
{
    Otp,
    Handwritten
}

/// <param name="DocumentType">Kind of document, e.g. "InspectionReport".</param>
/// <param name="ContentHash">SHA-256 of the content being signed; a code sent for another hash cannot sign it.</param>
public sealed record DocumentToSign(string DocumentType, Guid DocumentId, string Title, string ContentHash);

public sealed record DocumentSigner(Guid UserId, string FullName, string Email, string? Phone);

/// <param name="RecordedBy">User whose session recorded the signature (the client, or the operator at the counter).</param>
public sealed record SigningOrigin(Guid? RecordedBy, string? IpAddress, string? UserAgent);

public sealed record DocumentOtpSent(Guid ChallengeId, NotificationChannel Channel, string SentTo, DateTime ExpiresAt, int AttemptsLeft);

public sealed record DocumentSignatureInfo(
    Guid SignatureId,
    DocumentSignatureMethod Method,
    string SignerName,
    string ContentHash,
    DateTime SignedAt,
    string? IpAddress,
    string? UserAgent,
    string? ImageKey,
    string? ImageSha256);

public interface IDocumentSigningService
{
    /// <summary>Sends a signing code to the signer (rate limited per document).</summary>
    Task<Result<DocumentOtpSent>> SendOtpAsync(DocumentToSign document, DocumentSigner signer, NotificationChannel channel, CancellationToken cancellationToken = default);

    /// <summary>Checks the code (validity, tries, same content hash) and records the signature.</summary>
    Task<Result<DocumentSignatureInfo>> SignWithOtpAsync(DocumentToSign document, DocumentSigner signer, Guid challengeId, string code, SigningOrigin origin, CancellationToken cancellationToken = default);

    /// <summary>Stores the drawn signature (PNG, base64 or data URL) and records the signature.</summary>
    Task<Result<DocumentSignatureInfo>> SignHandwrittenAsync(DocumentToSign document, DocumentSigner signer, string imageBase64, SigningOrigin origin, CancellationToken cancellationToken = default);
}
