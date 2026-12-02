using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Signing;
using RentCar.Shared.Auth;
using RentCar.Shared.Files;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Contracts.Application;

/// <summary>
/// Digital signing (spec §6): a 6-digit OTP sent by e-mail / SMS (10 min, 3 tries) and the signature drawn on the
/// screen at handover (PNG in file storage). Each signature keeps the time, the IP, the device and the SHA-256 of
/// the signed content.
/// </summary>
public sealed class ContractSigningService(
    IContractsRepository repository,
    IOtpCodeGenerator codes,
    INotificationSender notifications,
    ICustomerDirectory customers,
    IFileStorage files,
    ICurrentUser currentUser,
    IClock clock,
    IOptions<ContractsOptions> options,
    ILogger<ContractSigningService> logger)
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public async Task<Result<OtpChallengeDto>> RequestOtpAsync(Guid contractId, RequestOtpRequest request, CancellationToken cancellationToken = default)
    {
        var contract = await repository.GetAsync(contractId, cancellationToken);
        if (contract is null) return ContractErrors.NotFound(contractId);

        var allowed = contract.CanAcceptSignature(SignatureMethod.Otp, request.AddendumId);
        if (allowed.IsFailure) return allowed.Error;

        var destination = await DestinationAsync(contract, request.Channel, cancellationToken);
        if (destination.IsFailure) return destination.Error;

        var limited = await CheckRateLimitAsync(contract.Id, cancellationToken);
        if (limited is not null) return limited;

        foreach (var pending in await repository.ListPendingChallengesAsync(contract.Id, request.AddendumId, cancellationToken))
        {
            pending.Supersede();
        }

        var code = codes.Generate();
        var otp = options.Value.Otp;
        var challenge = OtpChallenge.Issue(
            contract.Id, request.AddendumId, code, request.Channel,
            request.Channel == NotificationChannel.Sms ? ContactMasking.Phone(destination.Value) : ContactMasking.Email(destination.Value),
            contract.VersionToSign(request.AddendumId), contract.HashToSign(request.AddendumId),
            clock.UtcNow, TimeSpan.FromMinutes(otp.ValidityMinutes), otp.MaxAttempts);
        repository.Add(challenge);

        if (request.AddendumId is null)
        {
            var started = contract.StartSigning();
            if (started.IsFailure) return started.Error;
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;

        var document = request.AddendumId is { } id ? contract.FindAddendum(id)!.Number : contract.Number;
        var sent = await notifications.SendAsync(new NotificationMessage(
            request.Channel, destination.Value,
            $"Cod de semnare {document}",
            $"Codul pentru semnarea documentului {document} este {code}. Este valabil {otp.ValidityMinutes} minute. Nu îl comunicați altor persoane.",
            contract.CustomerId, Topic: NotificationTopics.Otp), cancellationToken);
        if (sent.IsFailure)
        {
            challenge.Supersede();
            await repository.SaveChangesAsync(cancellationToken);
            return ContractErrors.NotificationFailed(sent.Error.Message);
        }

        return challenge.ToDto();
    }

    public async Task<Result<ContractDto>> SignWithOtpAsync(Guid contractId, SignWithOtpRequest request, SignatureContext context, CancellationToken cancellationToken = default)
    {
        var challenge = await repository.GetChallengeAsync(request.ChallengeId, cancellationToken);
        if (challenge is null || challenge.ContractId != contractId) return ContractErrors.OtpNotFound(request.ChallengeId);

        var contract = await repository.GetAsync(contractId, cancellationToken);
        if (contract is null) return ContractErrors.NotFound(contractId);

        var now = clock.UtcNow;
        var verified = challenge.Verify(request.Code, contract.HashToSign(challenge.AddendumId), now);
        if (verified.IsFailure)
        {
            await repository.SaveChangesAsync(cancellationToken); // the used attempt / new status must stick
            return verified.Error;
        }

        var signature = ContractSignature.ByOtp(contract, challenge.AddendumId, challenge.Id, currentUser.UserId, now, context.IpAddress, context.UserAgent);
        var added = contract.AddSignature(signature, now);
        if (added.IsFailure) return added.Error;

        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : contract.ToDto();
    }

    public async Task<Result<ContractDto>> AddHandwrittenSignatureAsync(
        Guid contractId, HandwrittenSignatureRequest request, SignatureContext context, CancellationToken cancellationToken = default)
    {
        var image = DecodePng(request.ImageBase64, options.Value.MaxSignatureImageKb);
        if (image.IsFailure) return image.Error;

        var contract = await repository.GetAsync(contractId, cancellationToken);
        if (contract is null) return ContractErrors.NotFound(contractId);

        var allowed = contract.CanAcceptSignature(SignatureMethod.Handwritten, addendumId: null);
        if (allowed.IsFailure) return allowed.Error;

        var stored = await files.SaveAsync("contracts/signatures", $"{contract.Number}-v{contract.CurrentVersion}.png", "image/png", image.Value, cancellationToken);

        var now = clock.UtcNow;
        var signature = ContractSignature.Handwritten(contract, stored.Key, stored.Sha256, currentUser.UserId, now, context.IpAddress, context.UserAgent);
        var added = contract.AddSignature(signature, now);
        var saved = added.IsSuccess ? await repository.SaveChangesAsync(cancellationToken) : added;
        if (saved.IsFailure)
        {
            await files.DeleteAsync(stored.Key, cancellationToken);
            return saved.Error;
        }

        logger.LogInformation("Drawn signature added to contract {Number} (v{Version})", contract.Number, contract.CurrentVersion);
        return contract.ToDto();
    }

    /// <summary>
    /// Sliding window per contract (every document of it, every channel): at most N codes in M minutes
    /// (default 3 in 10). Failed sends count too — each one may have reached the client.
    /// </summary>
    private async Task<Error?> CheckRateLimitAsync(Guid contractId, CancellationToken cancellationToken)
    {
        var otp = options.Value.Otp;
        var issued = await repository.ListChallengeIssueTimesAsync(contractId, clock.UtcNow - TimeSpan.FromMinutes(otp.RequestWindowMinutes), cancellationToken);
        var limited = OtpRateLimit.Check(issued, otp);
        if (limited is not null)
        {
            logger.LogWarning("Signing code rate limit reached for contract {ContractId} ({Count} in {Minutes} min)", contractId, issued.Count, otp.RequestWindowMinutes);
        }

        return limited;
    }

    /// <summary>Base64 (optionally a data URL) → PNG bytes, checking the PNG header and the size limit.</summary>
    internal static Result<byte[]> DecodePng(string base64, int maxKb)
    {
        var payload = base64.Trim();
        var comma = payload.IndexOf(',');
        if (payload.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0)
        {
            if (!payload[..comma].Contains("image/png", StringComparison.OrdinalIgnoreCase))
                return ContractErrors.InvalidSignatureImage("Only PNG images are accepted.");
            payload = payload[(comma + 1)..];
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(payload);
        }
        catch (FormatException)
        {
            return ContractErrors.InvalidSignatureImage("The image is not valid base64.");
        }

        if (bytes.Length > maxKb * 1024) return ContractErrors.InvalidSignatureImage($"The image is larger than {maxKb} KB.");
        if (bytes.Length <= PngSignature.Length || !bytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
            return ContractErrors.InvalidSignatureImage("The image is not a PNG.");

        return bytes;
    }

    private async Task<Result<string>> DestinationAsync(RentalContract contract, NotificationChannel channel, CancellationToken cancellationToken)
    {
        if (channel == NotificationChannel.Email) return contract.Terms.Customer.Email;

        var phone = contract.Terms.Customer.Phone ?? (await customers.GetCustomerAsync(contract.CustomerId, cancellationToken))?.Phone;
        return string.IsNullOrWhiteSpace(phone) ? ContractErrors.PhoneMissing : phone;
    }
}
