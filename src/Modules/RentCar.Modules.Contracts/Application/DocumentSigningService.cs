using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Signing;
using RentCar.Shared.Files;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Contracts.Application;

/// <summary>
/// The Contracts signing mechanism offered to other modules (<see cref="IDocumentSigningService"/> in Shared):
/// the same OTP rules (validity, tries, content hash, request rate limit) and the same drawn-signature storage
/// as for contracts. Not behind the tenant proxy: the calling module checks who may sign its document.
/// </summary>
internal sealed class DocumentSigningService(
    IContractsRepository repository,
    IOtpCodeGenerator codes,
    INotificationSender notifications,
    IFileStorage files,
    IClock clock,
    IOptions<ContractsOptions> options,
    ILogger<DocumentSigningService> logger) : IDocumentSigningService
{
    public async Task<Result<DocumentOtpSent>> SendOtpAsync(DocumentToSign document, DocumentSigner signer, NotificationChannel channel, CancellationToken cancellationToken = default)
    {
        if (await repository.GetDocumentSignatureAsync(document.DocumentType, document.DocumentId, document.ContentHash, DocumentSignatureMethod.Otp, cancellationToken) is not null)
        {
            return ContractErrors.AlreadySigned(SignatureMethod.Otp);
        }

        var destination = channel == NotificationChannel.Sms ? signer.Phone : signer.Email;
        if (string.IsNullOrWhiteSpace(destination)) return ContractErrors.PhoneMissing;

        var otp = options.Value.Otp;
        var issued = await repository.ListDocumentChallengeIssueTimesAsync(
            document.DocumentType, document.DocumentId, clock.UtcNow - TimeSpan.FromMinutes(otp.RequestWindowMinutes), cancellationToken);
        if (OtpRateLimit.Check(issued, otp) is { } limited)
        {
            logger.LogWarning("Signing code rate limit reached for {Type} {DocumentId}", document.DocumentType, document.DocumentId);
            return limited;
        }

        foreach (var pending in await repository.ListPendingDocumentChallengesAsync(document.DocumentType, document.DocumentId, cancellationToken))
        {
            pending.Supersede();
        }

        var code = codes.Generate();
        var challenge = OtpChallenge.IssueForDocument(
            document.DocumentType, document.DocumentId, code, channel,
            channel == NotificationChannel.Sms ? ContactMasking.Phone(destination) : ContactMasking.Email(destination),
            document.ContentHash, clock.UtcNow, TimeSpan.FromMinutes(otp.ValidityMinutes), otp.MaxAttempts);
        repository.Add(challenge);

        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;

        var sent = await notifications.SendAsync(new NotificationMessage(
            channel, destination,
            $"Cod de semnare {document.Title}",
            $"Codul pentru semnarea documentului {document.Title} este {code}. Este valabil {otp.ValidityMinutes} minute. Nu îl comunicați altor persoane.",
            signer.UserId, Topic: NotificationTopics.Otp), cancellationToken);
        if (sent.IsFailure)
        {
            challenge.Supersede();
            await repository.SaveChangesAsync(cancellationToken);
            return ContractErrors.NotificationFailed(sent.Error.Message);
        }

        return new DocumentOtpSent(challenge.Id, channel, challenge.MaskedDestination, challenge.ExpiresAt, challenge.AttemptsLeft);
    }

    public async Task<Result<DocumentSignatureInfo>> SignWithOtpAsync(
        DocumentToSign document, DocumentSigner signer, Guid challengeId, string code, SigningOrigin origin, CancellationToken cancellationToken = default)
    {
        var challenge = await repository.GetChallengeAsync(challengeId, cancellationToken);
        if (challenge is null || !challenge.IsFor(document.DocumentType, document.DocumentId)) return ContractErrors.OtpNotFound(challengeId);

        if (await repository.GetDocumentSignatureAsync(document.DocumentType, document.DocumentId, document.ContentHash, DocumentSignatureMethod.Otp, cancellationToken) is not null)
        {
            return ContractErrors.AlreadySigned(SignatureMethod.Otp);
        }

        var verified = challenge.Verify(code, document.ContentHash, clock.UtcNow);
        if (verified.IsFailure)
        {
            await repository.SaveChangesAsync(cancellationToken); // the used attempt / new status must stick
            return verified.Error;
        }

        var signature = DocumentSignature.ByOtp(document, signer.FullName, signer.UserId, challenge.Id, origin, clock.UtcNow);
        return await RecordAsync(signature, cancellationToken);
    }

    public async Task<Result<DocumentSignatureInfo>> SignHandwrittenAsync(
        DocumentToSign document, DocumentSigner signer, string imageBase64, SigningOrigin origin, CancellationToken cancellationToken = default)
    {
        var image = ContractSigningService.DecodePng(imageBase64, options.Value.MaxSignatureImageKb);
        if (image.IsFailure) return image.Error;

        if (await repository.GetDocumentSignatureAsync(document.DocumentType, document.DocumentId, document.ContentHash, DocumentSignatureMethod.Handwritten, cancellationToken) is not null)
        {
            return ContractErrors.AlreadySigned(SignatureMethod.Handwritten);
        }

        var stored = await files.SaveAsync("signatures/documents", $"{document.DocumentType}-{document.DocumentId:N}.png", "image/png", image.Value, cancellationToken);
        var recorded = await RecordAsync(DocumentSignature.Handwritten(document, signer, stored.Key, stored.Sha256, origin, clock.UtcNow), cancellationToken);
        if (recorded.IsFailure)
        {
            await files.DeleteAsync(stored.Key, cancellationToken);
        }

        return recorded;
    }

    private async Task<Result<DocumentSignatureInfo>> RecordAsync(DocumentSignature signature, CancellationToken cancellationToken)
    {
        repository.Add(signature);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;

        logger.LogInformation("{Method} signature of {Type} {DocumentId} recorded", signature.Method, signature.DocumentType, signature.DocumentId);
        return signature.ToInfo();
    }
}
