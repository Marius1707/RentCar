using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Application.Channels;
using RentCar.Modules.Notifications.Infrastructure.Channels;
using RentCar.Modules.Notifications.Infrastructure.Channels.Sms;

namespace RentCar.Tests.Notifications;

public sealed class SmsAdapterTests : IDisposable
{
    private readonly string outbox = Path.Combine(Path.GetTempPath(), "rentcar-sms-" + Guid.NewGuid().ToString("N"));
    private readonly TestTimeProvider time = new(new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero));
    private readonly IOptions<NotificationsOptions> options = Options.Create(new NotificationsOptions());

    public void Dispose()
    {
        if (Directory.Exists(outbox)) Directory.Delete(outbox, recursive: true);
    }

    private INotificationChannel Adapter(string provider) => provider == "Orange"
        ? new FakeOrangeSmsAdapter(new FakeOrangeSmsApi(outbox, time), options)
        : new FakeMoldcellSmsAdapter(new FakeMoldcellSmsClient(outbox, time), options);

    private static ChannelMessage Sms(string to, string body = "Predarea vehiculului este la 10:00.") =>
        new(Guid.NewGuid(), NotificationTopics.PickupReminder2h, NotificationChannel.Sms, null, to, "s", body, "ro", []);

    [Theory]
    [InlineData("Orange", "orange:/smsmessaging/v1/outbound/RentCar/requests/")]
    [InlineData("Moldcell", "moldcell:MC")]
    public async Task Both_providers_are_adapted_to_the_same_channel_interface(string provider, string referencePrefix)
    {
        var channel = Adapter(provider);

        var result = await channel.SendAsync(Sms("069 123 456"));

        Assert.True(result.Succeeded);
        Assert.StartsWith(referencePrefix, result.ProviderReference);
        Assert.Equal(NotificationChannel.Sms, channel.Channel);
        var file = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(outbox)));
        Assert.Contains("To: +37369123456", file); // each API got the number in its own format
        Assert.Contains("Predarea vehiculului este la 10:00.", file);
        Assert.Contains($"Provider: {provider.ToLowerInvariant()}", file);
    }

    [Theory]
    [InlineData("Orange", "+373 69 120000", false)]
    [InlineData("Moldcell", "+373 69 120000", false)]
    [InlineData("Orange", "+373 69 129999", true)]
    [InlineData("Moldcell", "+373 69 129999", true)]
    [InlineData("Orange", "12", true)]
    [InlineData("Moldcell", "abc", true)]
    public async Task Provider_errors_are_translated_to_transient_or_permanent_failures(string provider, string to, bool permanent)
    {
        var result = await Adapter(provider).SendAsync(Sms(to));

        Assert.False(result.Succeeded);
        Assert.Equal(permanent, result.Permanent);
        Assert.False(Directory.Exists(outbox) && Directory.GetFiles(outbox).Length > 0);
    }

    [Theory]
    [InlineData("069123456", "37369123456")]
    [InlineData("+373 69 123 456", "37369123456")]
    [InlineData("0037369123456", "37369123456")]
    [InlineData("69123456", "37369123456")]
    [InlineData("12", null)]
    [InlineData(null, null)]
    public void Phone_numbers_are_normalized(string? raw, string? expected) => Assert.Equal(expected, PhoneNumber.ToE164Digits(raw));
}

public sealed class EmailAdapterTests : IDisposable
{
    private readonly string pickup = Path.Combine(Path.GetTempPath(), "rentcar-mail-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(pickup)) Directory.Delete(pickup, recursive: true);
    }

    private sealed class ThrowingTransport(Exception exception) : IMailTransport
    {
        public Task<string> SendAsync(MimeMessage message, CancellationToken cancellationToken = default) => throw exception;
    }

    private sealed class FixedEnvironment(string root) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "RentCar.Api";
        public string ContentRootPath { get; set; } = root;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static ChannelMessage Mail(string to, params NotificationAttachment[] attachments) =>
        new(Guid.NewGuid(), NotificationTopics.ContractSigned, NotificationChannel.Email, null, to, "Contractul CTR-2026-000001 a fost semnat",
            "Bună ziua! Găsiți atașat contractul semnat. Codul pentru semnarea documentului CTR-2026-000001 este 123456.", "ro", attachments);

    [Fact]
    public async Task In_development_the_mail_is_written_as_an_eml_file_with_its_attachments()
    {
        var options = Options.Create(new NotificationsOptions { Email = new EmailOptions { PickupDirectory = pickup } });
        var channel = new EmailChannel(new PickupDirectoryMailTransport(options, new FixedEnvironment(Path.GetTempPath()), TimeProvider.System), options);
        var pdf = new NotificationAttachment("CTR-2026-000001.pdf", "application/pdf", "%PDF-1.7 test"u8.ToArray());

        var result = await channel.SendAsync(Mail("Ion Popescu <ion@example.md>", pdf));

        Assert.True(result.Succeeded);
        Assert.StartsWith("pickup:", result.ProviderReference);
        var path = Assert.Single(Directory.GetFiles(pickup, "*.eml"));
        var raw = await File.ReadAllTextAsync(path);
        Assert.Contains("documentului CTR-2026-000001 este 123456", raw); // 8bit body: readable as is
        var parsed = await MimeMessage.LoadAsync(path);
        Assert.Equal("ion@example.md", parsed.To.Mailboxes.Single().Address);
        Assert.Equal("noreply@rentcar.local", parsed.From.Mailboxes.Single().Address);
        Assert.Equal("Contractul CTR-2026-000001 a fost semnat", parsed.Subject);
        Assert.StartsWith("Bună ziua!", parsed.TextBody);
        var attachment = Assert.IsType<MimePart>(Assert.Single(parsed.Attachments));
        Assert.Equal("CTR-2026-000001.pdf", attachment.FileName);
        using var content = new MemoryStream();
        await attachment.Content!.DecodeToAsync(content);
        Assert.Equal(pdf.Content, content.ToArray());
    }

    [Fact]
    public async Task An_invalid_address_is_a_permanent_failure()
    {
        var options = Options.Create(new NotificationsOptions());
        var channel = new EmailChannel(new ThrowingTransport(new InvalidOperationException("never called")), options);

        var result = await channel.SendAsync(Mail("not-an-address"));

        Assert.True(result.Permanent);
    }

    [Fact]
    public async Task Smtp_errors_are_permanent_for_a_rejected_mailbox_and_transient_for_connection_problems()
    {
        var options = Options.Create(new NotificationsOptions());

        var rejected = await new EmailChannel(new ThrowingTransport(new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "no such user")), options)
            .SendAsync(Mail("ion@example.md"));
        var down = await new EmailChannel(new ThrowingTransport(new IOException("connection refused")), options).SendAsync(Mail("ion@example.md"));
        var busy = await new EmailChannel(new ThrowingTransport(new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.MailboxBusy, "try later")), options)
            .SendAsync(Mail("ion@example.md"));

        Assert.Equal((false, true), (rejected.Succeeded, rejected.Permanent));
        Assert.Equal((false, false), (down.Succeeded, down.Permanent));
        Assert.Equal((false, false), (busy.Succeeded, busy.Permanent));
    }
}
