using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Contracts.Application;
using RentCar.Modules.Contracts.Domain.Signing;
using static RentCar.Tests.Contracts.ContractTestData;

namespace RentCar.Tests.Contracts;

/// <summary>The Contracts signing mechanism offered to other modules (IDocumentSigningService), e.g. for inspection reports.</summary>
public sealed class DocumentSigningTests
{
    private static readonly DocumentToSign Report = new("InspectionReport", Guid.NewGuid(), "INSP-0000ABCD", "hash-v1");
    private static readonly DocumentSigner Signer = new(CustomerId, "Ion Popescu", "ion.popescu@example.md", "+373 69 123 456");
    private static readonly SigningOrigin Origin = new(null, "10.0.0.9", "Tablet/2.0");

    private static DocumentSigningService Service(ContractsHarness h) =>
        new(h.Repository, h.Codes, h.Notifications, h.Files, h.Clock, Options.Create(new ContractsOptions()), NullLogger<DocumentSigningService>.Instance);

    [Fact]
    public async Task A_document_of_another_module_is_signed_with_an_otp_on_its_hash()
    {
        var h = new ContractsHarness();
        var signing = Service(h);

        var sent = Ok(await signing.SendOtpAsync(Report, Signer, NotificationChannel.Sms));
        var signature = Ok(await signing.SignWithOtpAsync(Report, Signer, sent.ChallengeId, "123456", Origin));

        Assert.Equal("*********56", sent.SentTo);
        Assert.Equal((DocumentSignatureMethod.Otp, "Ion Popescu", "hash-v1", "10.0.0.9"), (signature.Method, signature.SignerName, signature.ContentHash, signature.IpAddress));
        var challenge = h.Repository.Challenges.Single();
        Assert.Null(challenge.ContractId);
        Assert.True(challenge.IsFor("InspectionReport", Report.DocumentId));
        await h.Notifications.Received(1).SendAsync(Arg.Is<NotificationMessage>(m => m.Body.Contains("INSP-0000ABCD este 123456")), Arg.Any<CancellationToken>());
        Assert.Equal("Contracts.AlreadySigned", (await signing.SendOtpAsync(Report, Signer, NotificationChannel.Email)).Error.Code);
    }

    [Fact]
    public async Task The_same_otp_rules_apply_wrong_code_changed_content_rate_limit()
    {
        var h = new ContractsHarness();
        var signing = Service(h);
        var sent = Ok(await signing.SendOtpAsync(Report, Signer, NotificationChannel.Email));

        Assert.Equal("Contracts.OtpInvalid", (await signing.SignWithOtpAsync(Report, Signer, sent.ChallengeId, "000000", Origin)).Error.Code);
        Assert.Equal("Contracts.OtpSuperseded", (await signing.SignWithOtpAsync(Report with { ContentHash = "hash-v2" }, Signer, sent.ChallengeId, "123456", Origin)).Error.Code);
        Assert.Equal("Contracts.OtpNotFound", (await signing.SignWithOtpAsync(Report with { DocumentId = Guid.NewGuid() }, Signer, sent.ChallengeId, "123456", Origin)).Error.Code);

        Ok(await signing.SendOtpAsync(Report, Signer, NotificationChannel.Email));
        Ok(await signing.SendOtpAsync(Report, Signer, NotificationChannel.Email));
        Assert.Equal("Contracts.OtpRateLimited", (await signing.SendOtpAsync(Report, Signer, NotificationChannel.Email)).Error.Code);
        Ok(await signing.SendOtpAsync(Report with { DocumentId = Guid.NewGuid() }, Signer, NotificationChannel.Email)); // per document
    }

    [Fact]
    public async Task A_drawn_signature_is_stored_and_recorded_once_per_content()
    {
        var h = new ContractsHarness();
        var signing = Service(h);
        var png = Convert.ToBase64String(Png());

        var signature = Ok(await signing.SignHandwrittenAsync(Report, Signer, png, Origin));
        var again = await signing.SignHandwrittenAsync(Report, Signer, png, Origin);

        Assert.Equal(DocumentSignatureMethod.Handwritten, signature.Method);
        Assert.NotNull(signature.ImageKey);
        Assert.Equal("Contracts.AlreadySigned", again.Error.Code);
        await h.Files.Received(1).SaveAsync("signatures/documents", Arg.Any<string>(), "image/png", Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
        Assert.Equal("Contracts.InvalidSignatureImage", (await signing.SignHandwrittenAsync(Report with { ContentHash = "x" }, Signer, "R0lGODlh", Origin)).Error.Code);
    }
}
