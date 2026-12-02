using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Admin;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Modules.Payments.Domain;
using RentCar.Shared.Auth;
using RentCar.Shared.Files;

namespace RentCar.Tests.Identity;

internal sealed class InMemoryFileStorage : IFileStorage
{
    public Dictionary<string, byte[]> Files { get; } = [];

    public Task<StoredFile> SaveAsync(string folder, string fileName, string contentType, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        var key = $"{folder}/{Guid.NewGuid():N}-{fileName}";
        Files[key] = content.ToArray();
        return Task.FromResult(new StoredFile(key, contentType, content.Length, "sha"));
    }

    public Task<byte[]?> ReadAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult(Files.GetValueOrDefault(key));

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        Files.Remove(key);
        return Task.CompletedTask;
    }
}

public sealed class PrivacyTests
{
    private static readonly string Png = "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]);

    private readonly SecurityHarness _h = new();

    private readonly InMemoryIdentityAdminRepository _admin;
    private readonly InMemoryFileStorage _files = new();
    private readonly ICustomerBookingActivity _bookings = Substitute.For<ICustomerBookingActivity>();
    private readonly IPersonalDataExporter _bookingExporter = Substitute.For<IPersonalDataExporter>();

    public PrivacyTests()
    {
        _admin = new InMemoryIdentityAdminRepository(_h.Users);
        _bookingExporter.Section.Returns("booking");
        _bookingExporter.ExportAsync(default).ReturnsForAnyArgs(new[] { new { BookingId = Guid.Empty, Total = 900m } });
        NoActivity();
    }

    private void NoActivity(bool open = false, DateTime? lastRental = null) =>
        _bookings.GetAsync(default!).ReturnsForAnyArgs(c => (c.Arg<IReadOnlyCollection<Guid>>() ?? []).Select(id => new CustomerBookingActivity(id, open, lastRental)).ToList());

    private PrivacyService Service(User me) => new(
        _h.Users, new TestCurrentUser(me.Role, me.PartnerId, me.Id), _files,
        [new IdentityPersonalDataExporter(_h.Users), _bookingExporter], _bookings, new TestRequestOrigin(), _admin, Options.Create(_h.Privacy), _h.Clock,
        new DocumentPhotoRequestValidator(), NullLogger<PrivacyService>.Instance);

    private async Task<User> ClientAsync()
    {
        await _h.Auth.RegisterClientAsync(SecurityHarness.Client("ion@example.md"));
        return _h.Users.Users.Single(u => u.Role == UserRole.Client);
    }

    [Fact]
    public async Task Document_photos_accept_only_jpeg_or_png()
    {
        var client = await ClientAsync();
        var privacy = Service(client);

        var ok = await privacy.UploadDocumentPhotoAsync(new DocumentPhotoRequest(DocumentPhotoKind.IdentityCard, Png));
        var notAnImage = await privacy.UploadDocumentPhotoAsync(new DocumentPhotoRequest(DocumentPhotoKind.IdentityCard, Convert.ToBase64String("%PDF-1.7"u8.ToArray())));

        Assert.True(ok.IsSuccess);
        Assert.Equal("image/png", ok.Value.ContentType);
        Assert.Equal("Identity.DocumentPhoto.Invalid", notAnImage.Error.Code);
        Assert.Single(_files.Files);
    }

    [Fact]
    public async Task The_export_is_a_zip_with_every_module_section_the_photos_and_a_manifest()
    {
        var client = await ClientAsync();
        var privacy = Service(client);
        await privacy.UploadDocumentPhotoAsync(new DocumentPhotoRequest(DocumentPhotoKind.DrivingLicense, Png));

        var export = await privacy.ExportAsync(null);

        using var zip = new ZipArchive(new MemoryStream(export.Value.Content));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("identity.json", names);
        Assert.Contains("booking.json", names);
        Assert.Contains("manifest.json", names);
        Assert.Single(names, n => n.StartsWith("documents/DrivingLicense-"));
        using var identity = JsonDocument.Parse(zip.GetEntry("identity.json")!.Open());
        Assert.Equal("ion@example.md", identity.RootElement.GetProperty("account").GetProperty("email").GetString());
        Assert.Equal(3, identity.RootElement.GetProperty("consents").GetArrayLength());
    }

    [Fact]
    public async Task Another_client_cannot_export_or_erase_someone_else_but_an_admin_can()
    {
        var client = await ClientAsync();
        var stranger = User.RegisterClient("other@example.md", "A", "B", new ClientProfileDetails("+37360000000", "2000000000099", new DateOnly(1990, 1, 1), "X1", "B", new DateOnly(2010, 1, 1)), DateTime.UtcNow);
        var admin = _h.AddStaff("admin@rentcar.md", UserRole.Admin);

        Assert.Equal(Shared.Results.ErrorType.Forbidden, (await Service(stranger).ExportAsync(client.Id)).Error.Type);
        Assert.True((await Service(admin).ExportAsync(client.Id)).IsSuccess);
    }

    [Fact]
    public async Task Erasure_anonymises_the_account_deletes_the_photos_and_tells_the_other_modules()
    {
        var client = await ClientAsync();
        var privacy = Service(client);
        await privacy.UploadDocumentPhotoAsync(new DocumentPhotoRequest(DocumentPhotoKind.IdentityCard, Png));

        var erased = await privacy.EraseAsync(null);

        Assert.True(erased.IsSuccess);
        Assert.StartsWith("erased-", client.Email);
        Assert.Equal("Anonim", client.FirstName);
        Assert.False(client.IsActive);
        Assert.StartsWith("X", client.ClientProfile!.Idnp);
        Assert.Empty(client.DocumentPhotos);
        Assert.Empty(_files.Files);
        Assert.All(client.Consents, c => Assert.Null(c.IpAddress));
        Assert.Contains(client.DomainEvents, e => e is CustomerErasedIntegrationEvent ev && ev.CustomerId == client.Id);
        Assert.Equal("Identity.AlreadyAnonymized", (await privacy.EraseAsync(null)).Error.Code);
        Assert.Equal("Identity.InvalidCredentials", (await _h.Auth.LoginAsync(new LoginRequest("ion@example.md", SecurityHarness.Password))).Error.Code);
    }

    [Fact]
    public async Task Erasure_waits_until_the_bookings_are_closed()
    {
        var client = await ClientAsync();
        NoActivity(open: true);

        Assert.Equal("Identity.Erasure.OpenBookings", (await Service(client).EraseAsync(null)).Error.Code);
        Assert.False(client.IsAnonymized);
    }

    [Fact]
    public async Task Marketing_consent_can_be_withdrawn_and_the_history_is_kept()
    {
        var client = await ClientAsync();

        var after = await Service(client).SetMarketingConsentAsync(new MarketingConsentRequest(true));
        await Service(client).SetMarketingConsentAsync(new MarketingConsentRequest(false));

        Assert.True(after.Value.Single(c => c.Type == ConsentType.Marketing).Granted);
        Assert.False(client.HasConsent(ConsentType.Marketing));
        Assert.Equal(3, client.Consents.Count(c => c.Type == ConsentType.Marketing));
    }

    [Fact]
    public async Task Retention_deletes_document_photos_months_after_the_last_rental_only()
    {
        var oldClient = await ClientAsync();
        await Service(oldClient).UploadDocumentPhotoAsync(new DocumentPhotoRequest(DocumentPhotoKind.IdentityCard, Png));
        _h.Clock.Advance(TimeSpan.FromDays(200));
        var lastRental = _h.Clock.GetUtcNow().UtcDateTime.AddMonths(-7);
        var recent = _h.Clock.GetUtcNow().UtcDateTime.AddMonths(-2);
        _bookings.GetAsync(default!).ReturnsForAnyArgs([new CustomerBookingActivity(oldClient.Id, false, lastRental)]);
        var retention = new DocumentRetentionService(_h.Users, _bookings, _files, Options.Create(_h.Privacy), _h.Clock, NullLogger<DocumentRetentionService>.Instance);

        var run = await retention.RunAsync();
        Assert.Equal(new RetentionRunDto(1, 1), run);
        Assert.Empty(_files.Files);

        await Service(oldClient).UploadDocumentPhotoAsync(new DocumentPhotoRequest(DocumentPhotoKind.IdentityCard, Png));
        _bookings.GetAsync(default!).ReturnsForAnyArgs([new CustomerBookingActivity(oldClient.Id, false, recent)]);
        Assert.Equal(0, (await retention.RunAsync()).PhotosDeleted);
    }

    [Fact]
    public void Other_modules_forget_what_is_not_kept_by_law()
    {
        var payment = Payment.Create(new ChargeRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 100m, "MDL", PaymentMethod.Card, "x", "tok"));
        payment.MarkCompleted("ref", "Maib", "card-token", DateTime.UtcNow);

        Assert.True(payment.ForgetCardToken());
        Assert.Null(payment.CardToken);
        Assert.False(payment.ForgetCardToken());
        Assert.Equal(100m, payment.Amount); // the payment itself stays (fiscal records)
    }

    [Fact]
    public async Task Exports_and_erasures_are_recorded_as_privacy_requests_with_their_outcome_and_only_ids()
    {
        var client = await ClientAsync();
        var admin = _h.AddStaff("admin@rentcar.md", UserRole.Admin);
        Assert.True((await Service(client).ExportAsync(null)).IsSuccess);
        NoActivity(open: true);
        Assert.Equal("Identity.Erasure.OpenBookings", (await Service(admin).EraseAsync(client.Id)).Error.Code);
        NoActivity();
        Assert.True((await Service(admin).EraseAsync(client.Id)).IsSuccess);

        Assert.Equal(
            [(PrivacyRequestKind.Export, PrivacyRequestStatus.Completed, false), (PrivacyRequestKind.Erasure, PrivacyRequestStatus.Refused, true), (PrivacyRequestKind.Erasure, PrivacyRequestStatus.Completed, true)],
            _admin.PrivacyRequests.Select(r => (r.Kind, r.Status, r.ByAdmin)));
        var service = new IdentityAdminService(_h.Users, _admin, new TestCurrentUser(UserRole.Admin, null, admin.Id), Options.Create(_h.Privacy), _h.Clock,
            new UserListQueryValidator(), new AdminReasonRequestValidator());
        var listed = (await service.ListPrivacyRequestsAsync(new PrivacyRequestQuery())).Value.Items;
        Assert.Equal(3, listed.Count);
        Assert.All(listed, r => Assert.True(r.SubjectErased && r.SubjectLabel is null)); // the journal does not bring the e-mail back
        Assert.Single((await service.ListPrivacyRequestsAsync(new PrivacyRequestQuery { Status = PrivacyRequestStatus.Refused })).Value.Items);
    }
}
