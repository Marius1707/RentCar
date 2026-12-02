using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Application.Channels;

namespace RentCar.Modules.Notifications.Infrastructure.Channels;

/// <summary>Where a built MIME message goes: an SMTP server, or (Development) a pickup folder of .eml files.</summary>
internal interface IMailTransport
{
    /// <returns>A reference of the sent message (SMTP response / file name).</returns>
    Task<string> SendAsync(MimeMessage message, CancellationToken cancellationToken = default);
}

/// <summary>
/// ADAPTER — e-mail over SMTP with MailKit / MimeKit. Turns a <see cref="ChannelMessage"/> into a MIME message (plain
/// text, UTF-8, 8bit, attachments such as the contract PDF) and hands it to the configured transport. Bad addresses
/// and mailbox errors are permanent; connection problems are transient (retried).
/// </summary>
internal sealed class EmailChannel(IMailTransport transport, IOptions<NotificationsOptions> options) : INotificationChannel
{
    public NotificationChannel Channel => NotificationChannel.Email;

    public async Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken = default)
    {
        if (!MailboxAddress.TryParse(message.Destination, out var to) || !to.Address.Contains('@'))
        {
            return ChannelResult.Rejected($"'{message.Destination}' is not a valid e-mail address.");
        }

        var mime = Build(message, to, options.Value.Email);
        try
        {
            return ChannelResult.Ok(await transport.SendAsync(mime, cancellationToken));
        }
        catch (SmtpCommandException ex) when (ex.ErrorCode is SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.SenderNotAccepted
                                                  || (int)ex.StatusCode >= 500)
        {
            return ChannelResult.Rejected($"SMTP {(int)ex.StatusCode}: {ex.Message}");
        }
        catch (Exception ex) when (ex is SmtpCommandException or SmtpProtocolException or ServiceNotConnectedException or IOException
                                       or System.Net.Sockets.SocketException or AuthenticationException or TimeoutException)
        {
            return ChannelResult.Transient($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    internal static MimeMessage Build(ChannelMessage message, MailboxAddress to, EmailOptions options)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(options.FromName, options.FromAddress));
        mime.To.Add(to);
        mime.Subject = message.Subject;
        mime.MessageId = $"{message.LogId:N}@{options.FromAddress.Split('@').Last()}";
        mime.Headers.Add("X-RentCar-Topic", message.Topic);
        mime.Headers.Add("Content-Language", message.Language);

        var text = new TextPart("plain") { Text = message.Body, ContentTransferEncoding = ContentEncoding.EightBit };
        text.ContentType.Charset = "utf-8";
        if (message.Attachments.Count == 0)
        {
            mime.Body = text;
            return mime;
        }

        var mixed = new Multipart("mixed") { text };
        foreach (var a in message.Attachments)
        {
            mixed.Add(new MimePart(ContentType.Parse(a.ContentType))
            {
                Content = new MimeContent(new MemoryStream(a.Content)),
                ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                ContentTransferEncoding = ContentEncoding.Base64,
                FileName = a.FileName
            });
        }

        mime.Body = mixed;
        return mime;
    }
}

/// <summary>Real SMTP (MailKit). The password comes from User Secrets (Notifications:Email:Password).</summary>
internal sealed class SmtpMailTransport(IOptions<NotificationsOptions> options) : IMailTransport
{
    public async Task<string> SendAsync(MimeMessage message, CancellationToken cancellationToken = default)
    {
        var o = options.Value.Email;
        using var client = new SmtpClient { Timeout = Math.Max(1, o.TimeoutSeconds) * 1000 };
        var security = Enum.TryParse<SecureSocketOptions>(o.Security, ignoreCase: true, out var s) ? s : SecureSocketOptions.Auto;
        await client.ConnectAsync(o.Host, o.Port, security, cancellationToken);
        if (!string.IsNullOrEmpty(o.Username)) await client.AuthenticateAsync(o.Username, o.Password ?? string.Empty, cancellationToken);
        var response = await client.SendAsync(message, cancellationToken);
        if (response.RejectedRecipients.Count > 0 && response.AcceptedRecipients.Count == 0)
        {
            throw new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, response.ResponseText);
        }

        await client.DisconnectAsync(quit: true, cancellationToken);
        return $"smtp:{response.ResponseText}";
    }
}

/// <summary>Development: every e-mail becomes a .eml file in <c>Notifications:Email:PickupDirectory</c> (default App_Data/mail).</summary>
internal sealed class PickupDirectoryMailTransport(IOptions<NotificationsOptions> options, IHostEnvironment environment, TimeProvider time) : IMailTransport
{
    public async Task<string> SendAsync(MimeMessage message, CancellationToken cancellationToken = default)
    {
        var configured = options.Value.Email.PickupDirectory;
        var directory = Path.IsPathRooted(configured) ? configured : Path.Combine(environment.ContentRootPath, configured);
        Directory.CreateDirectory(directory);

        var name = $"{time.GetUtcNow():yyyyMMdd-HHmmss-fff}-{(message.MessageId ?? Guid.NewGuid().ToString("N")).Split('@')[0]}.eml";
        var path = Path.Combine(directory, name);
        await message.WriteToAsync(path, cancellationToken);
        return $"pickup:{name}";
    }
}
