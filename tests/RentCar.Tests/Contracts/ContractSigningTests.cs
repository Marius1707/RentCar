using System.Text.Json;
using NSubstitute;
using RentCar.Modules.Contracts.Application;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Signing;
using static RentCar.Tests.Contracts.ContractTestData;

namespace RentCar.Tests.Contracts;

/// <summary>OTP (expired, wrong, too many tries), drawn signature, content hash.</summary>
public sealed class ContractSigningTests
{
    private static OtpChallenge Challenge(string code = "123456", string hash = "hash-v1") =>
        OtpChallenge.Issue(Guid.NewGuid(), null, code, NotificationChannel.Email, "i***@example.md", 1, hash, Now, TimeSpan.FromMinutes(10), maxAttempts: 3);

    // ---- OTP ----

    [Fact]
    public void Correct_code_within_ten_minutes_is_accepted_once()
    {
        var otp = Challenge();

        Ok(otp.Verify("123456", "hash-v1", Now.AddMinutes(9).AddSeconds(59)));

        Assert.Equal(OtpStatus.Verified, otp.Status);
        Assert.Equal("Contracts.OtpAlreadyUsed", otp.Verify("123456", "hash-v1", Now.AddMinutes(1)).Error.Code);
    }

    [Fact]
    public void Expired_code_is_rejected_even_if_correct()
    {
        var otp = Challenge();

        var result = otp.Verify("123456", "hash-v1", Now.AddMinutes(10));

        Assert.Equal("Contracts.OtpExpired", result.Error.Code);
        Assert.Equal(OtpStatus.Expired, otp.Status);
    }

    [Fact]
    public void Wrong_code_uses_up_an_attempt()
    {
        var otp = Challenge();

        var result = otp.Verify("000000", "hash-v1", Now);

        Assert.Equal("Contracts.OtpInvalid", result.Error.Code);
        Assert.Contains("Attempts left: 2", result.Error.Message);
        Assert.Equal(2, otp.AttemptsLeft);
        Assert.Equal(OtpStatus.Pending, otp.Status);
    }

    [Fact]
    public void Third_wrong_code_locks_the_challenge_and_the_right_code_no_longer_works()
    {
        var otp = Challenge();

        Assert.Equal("Contracts.OtpInvalid", otp.Verify("111111", "hash-v1", Now).Error.Code);
        Assert.Equal("Contracts.OtpInvalid", otp.Verify("222222", "hash-v1", Now).Error.Code);
        Assert.Equal("Contracts.OtpTooManyAttempts", otp.Verify("333333", "hash-v1", Now).Error.Code);

        Assert.Equal(OtpStatus.Locked, otp.Status);
        Assert.Equal("Contracts.OtpTooManyAttempts", otp.Verify("123456", "hash-v1", Now).Error.Code);
    }

    [Fact]
    public void Code_sent_for_an_older_content_is_superseded()
    {
        var otp = Challenge();

        Assert.Equal("Contracts.OtpSuperseded", otp.Verify("123456", "hash-v2", Now).Error.Code);
        Assert.Equal(OtpStatus.Superseded, otp.Status);
    }

    [Fact]
    public void Only_a_hash_of_the_code_is_stored()
    {
        var otp = Challenge("987654");

        Assert.DoesNotContain("987654", otp.CodeHash);
        Assert.Equal(64, otp.CodeHash.Length);
    }

    [Fact]
    public async Task Requesting_a_code_sends_it_to_the_client_and_starts_the_signing()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());

        var dto = Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest(NotificationChannel.Email)));

        Assert.Equal("i**********@example.md", dto.SentTo);
        Assert.Equal(Now.AddMinutes(10), dto.ExpiresAt);
        Assert.Equal(3, dto.AttemptsLeft);
        Assert.Equal(RentalContractStatus.PendingSignature, contract.Status);
        await h.Notifications.Received(1).SendAsync(
            Arg.Is<NotificationMessage>(m => m.Channel == NotificationChannel.Email && m.Destination == "ion.popescu@example.md" && m.Body.Contains("123456")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_new_code_replaces_the_previous_one()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());
        var first = Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest()));

        Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest(NotificationChannel.Sms)));

        Assert.Equal(OtpStatus.Superseded, h.Repository.Challenges.Single(c => c.Id == first.ChallengeId).Status);
        await h.Notifications.Received(1).SendAsync(Arg.Is<NotificationMessage>(m => m.Channel == NotificationChannel.Sms && m.Destination == "+373 69 123 456"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task At_most_three_codes_can_be_requested_in_ten_minutes()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());
        for (var i = 0; i < 3; i++)
        {
            Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest()));
            h.Time.Advance(TimeSpan.FromMinutes(1)); // codes at 0, 1 and 2 minutes
        }

        var fourth = await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest(NotificationChannel.Sms)); // other channel counts too

        Assert.Equal("Contracts.OtpRateLimited", fourth.Error.Code);
        Assert.Equal(RentCar.Shared.Results.ErrorType.RateLimited, fourth.Error.Type);
        Assert.Equal(Now.AddMinutes(10).ToString("O"), fourth.Error.Details!["retryAfterUtc"].Single()); // when the first code leaves the window
        Assert.Equal(3, h.Repository.Challenges.Count);
        await h.Notifications.ReceivedWithAnyArgs(3).SendAsync(default!);
    }

    [Fact]
    public async Task The_window_slides_so_a_new_code_is_allowed_once_the_oldest_leaves_it()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());
        for (var i = 0; i < 3; i++)
        {
            Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest()));
        }

        h.Time.Advance(TimeSpan.FromMinutes(9).Add(TimeSpan.FromSeconds(59)));
        Assert.Equal("Contracts.OtpRateLimited", (await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest())).Error.Code);

        h.Time.Advance(TimeSpan.FromSeconds(1)); // exactly 10 minutes after the first ones
        Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest()));
    }

    [Fact]
    public async Task The_limit_is_per_contract()
    {
        var h = new ContractsHarness();
        var first = h.Store(Standard());
        var second = h.Store(Standard());
        for (var i = 0; i < 3; i++)
        {
            Ok(await h.Signing.RequestOtpAsync(first.Id, new RequestOtpRequest()));
        }

        Ok(await h.Signing.RequestOtpAsync(second.Id, new RequestOtpRequest()));
    }

    [Fact]
    public void Rate_limited_maps_to_http_429()
    {
        var result = (Microsoft.AspNetCore.Mvc.ObjectResult)RentCar.Shared.Api.ResultHttpExtensions.ToProblem(ContractErrors.OtpRateLimited(3, 10, Now));

        Assert.Equal(429, result.StatusCode);
    }

    [Fact]
    public async Task A_wrong_code_is_saved_so_the_attempt_counts()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());
        var otp = Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest()));
        var saves = h.Repository.Saves;

        var result = await h.Signing.SignWithOtpAsync(contract.Id, new SignWithOtpRequest(otp.ChallengeId, "000000"), ContractsHarness.Device);

        Assert.Equal("Contracts.OtpInvalid", result.Error.Code);
        Assert.Equal(saves + 1, h.Repository.Saves);
        Assert.Equal(1, h.Repository.Challenges.Single().Attempts);
        Assert.Empty(contract.Signatures);
    }

    [Fact]
    public async Task Otp_and_drawn_signature_sign_the_contract_with_time_ip_and_hash()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());
        var otp = Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest()));

        var afterOtp = Ok(await h.Signing.SignWithOtpAsync(contract.Id, new SignWithOtpRequest(otp.ChallengeId, "123456"), ContractsHarness.Device));
        Assert.Equal(RentalContractStatus.PendingSignature, afterOtp.Status);
        Assert.Equal([SignatureMethod.Handwritten], afterOtp.MissingSignatures);

        h.Time.Advance(TimeSpan.FromMinutes(2));
        var signed = Ok(await h.Signing.AddHandwrittenSignatureAsync(contract.Id,
            new HandwrittenSignatureRequest("data:image/png;base64," + Convert.ToBase64String(Png())), ContractsHarness.Device));

        Assert.Equal(RentalContractStatus.Signed, signed.Status);
        Assert.Equal(Now.AddMinutes(2), contract.SignedAt);
        Assert.Empty(signed.MissingSignatures);
        Assert.All(contract.Signatures, s =>
        {
            Assert.Equal("10.0.0.7", s.IpAddress);
            Assert.Equal("Tablet/1.0", s.UserAgent);
            Assert.Equal(contract.ContentHash, s.ContentHash);
            Assert.Equal(1, s.Version);
            Assert.Equal("Ion Popescu", s.SignerName);
        });
        Assert.NotNull(contract.Signatures.Single(s => s.Method == SignatureMethod.Handwritten).ImageKey);
        Assert.Single(contract.DomainEvents.OfType<ContractDocumentSignedDomainEvent>()); // → PDF by e-mail
        await h.Files.Received(1).SaveAsync("contracts/signatures", Arg.Any<string>(), "image/png", Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
        Assert.True(contract.ToSummary().IsReadyForHandover);
    }

    [Fact]
    public async Task A_code_sent_before_the_contract_changed_cannot_sign_the_new_version()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());
        var otp = Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest()));
        Ok(contract.Amend(Extension(contract), Now)); // e.g. vehicle reassigned meanwhile

        var result = await h.Signing.SignWithOtpAsync(contract.Id, new SignWithOtpRequest(otp.ChallengeId, "123456"), ContractsHarness.Device);

        Assert.Equal("Contracts.OtpSuperseded", result.Error.Code);
    }

    [Fact]
    public async Task An_addendum_is_signed_with_its_own_code()
    {
        var h = new ContractsHarness();
        var contract = h.Store(ContractMementoTests.SignedContract());
        Ok(contract.Activate(Now));
        Ok(contract.Amend(Extension(contract), Now));
        var addendum = contract.Addenda.Single();

        var otp = Ok(await h.Signing.RequestOtpAsync(contract.Id, new RequestOtpRequest(AddendumId: addendum.Id)));
        Ok(await h.Signing.SignWithOtpAsync(contract.Id, new SignWithOtpRequest(otp.ChallengeId, "123456"), ContractsHarness.Device));

        Assert.Equal(AddendumStatus.Signed, addendum.Status);
        Assert.Equal(addendum.ContentHash, contract.Signatures.Single(s => s.AddendumId == addendum.Id).ContentHash);
        Assert.Equal(RentalContractStatus.Active, contract.Status);
        Assert.False(contract.HasUnsignedAddenda);
    }

    [Fact]
    public async Task The_same_signature_cannot_be_given_twice()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());
        var png = Convert.ToBase64String(Png());
        Ok(await h.Signing.AddHandwrittenSignatureAsync(contract.Id, new HandwrittenSignatureRequest(png), ContractsHarness.Device));

        var again = await h.Signing.AddHandwrittenSignatureAsync(contract.Id, new HandwrittenSignatureRequest(png), ContractsHarness.Device);

        Assert.Equal("Contracts.AlreadySigned", again.Error.Code);
        await h.Files.ReceivedWithAnyArgs(1).SaveAsync(default!, default!, default!, default, default); // nothing stored the second time
    }

    [Theory]
    [InlineData("not base64!!", "base64")]
    [InlineData("R0lGODlhAQABAAAAACw=", "PNG")]                  // a GIF
    [InlineData("data:image/jpeg;base64,/9j/4AAQ", "PNG")]
    public void Drawn_signature_must_be_a_png(string payload, string expected)
    {
        var result = ContractSigningService.DecodePng(payload, 512);

        Assert.Equal("Contracts.InvalidSignatureImage", result.Error.Code);
        Assert.Contains(expected, result.Error.Message);
    }

    [Fact]
    public void Drawn_signature_has_a_size_limit()
    {
        var big = new byte[2048];
        Png().CopyTo(big, 0);

        Assert.Contains("larger than 1 KB", ContractSigningService.DecodePng(Convert.ToBase64String(big), 1).Error.Message);
    }

    [Fact]
    public void Signing_is_refused_once_the_contract_is_voided()
    {
        var contract = Standard();
        Ok(contract.Void("Cancelled", Now));

        var result = contract.CanAcceptSignature(SignatureMethod.Otp, null);

        Assert.Equal("Contracts.InvalidStatus", result.Error.Code);
    }

    // ---- Content hash ----

    [Fact]
    public void Hash_is_a_sha256_of_the_content_and_is_deterministic()
    {
        var a = Standard();
        var b = Standard();

        Assert.Matches("^[0-9a-f]{64}$", a.ContentHash);
        Assert.Equal(a.ContentHash, b.ContentHash);
        Assert.Equal(a.ContentHash, ContractContentHasher.HashContract(a.Number, a.CurrentVersion, a.Terms));
    }

    [Fact]
    public void Any_change_of_content_number_or_version_changes_the_hash()
    {
        var c = Standard();
        var hash = c.ContentHash;

        Assert.NotEqual(hash, ContractContentHasher.HashContract(c.Number, c.CurrentVersion, c.Terms with { Total = 1350.01m }));
        Assert.NotEqual(hash, ContractContentHasher.HashContract(c.Number, c.CurrentVersion, c.Terms with { Vehicle = c.Terms.Vehicle with { RegistrationNumber = "ABC 124" } }));
        Assert.NotEqual(hash, ContractContentHasher.HashContract(c.Number, c.CurrentVersion, c.Terms with { Conditions = c.Terms.Conditions + " " }));
        Assert.NotEqual(hash, ContractContentHasher.HashContract("CTR-2026-000002", c.CurrentVersion, c.Terms));
        Assert.NotEqual(hash, ContractContentHasher.HashContract(c.Number, 2, c.Terms));
    }

    [Fact]
    public void Hash_does_not_depend_on_how_amounts_were_stored()
    {
        var terms = Standard().Terms;
        var scaled = terms with { Total = 1350.00m, Deposit = 1000.000m };

        // jsonb round-trip, as the terms come back from the database
        var json = JsonSerializer.Serialize(terms, JsonSerializerOptions.Web);
        var reloaded = JsonSerializer.Deserialize<ContractTerms>(json, JsonSerializerOptions.Web)!;

        var hash = ContractContentHasher.HashContract("CTR-1", 1, terms);
        Assert.Equal(hash, ContractContentHasher.HashContract("CTR-1", 1, scaled));
        Assert.Equal(hash, ContractContentHasher.HashContract("CTR-1", 1, reloaded));
    }

    [Fact]
    public void A_signature_prepared_on_an_older_version_is_rejected()
    {
        var contract = Standard();
        var stale = ContractSignature.Handwritten(contract, "k.png", "ab", null, Now, null, null); // version 1, old hash
        Ok(contract.Amend(Extension(contract), Now));

        Assert.Equal("Contracts.ContentChanged", contract.AddSignature(stale, Now).Error.Code);
    }
}
