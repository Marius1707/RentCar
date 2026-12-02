using Microsoft.Extensions.Options;
using RentCar.Modules.Notifications.Application;
using RentCar.Modules.Notifications.Application.Channels;

namespace RentCar.Modules.Notifications.Infrastructure.Channels.Sms;

/// <summary>Moldovan phone numbers to E.164 digits ("069 123 456", "+373 69 123456" → "37369123456").</summary>
internal static class PhoneNumber
{
    public static string? ToE164Digits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());
        if (raw.TrimStart().StartsWith('+')) return digits.Length >= 10 ? digits : null;
        if (digits.StartsWith("00", StringComparison.Ordinal)) return digits.Length >= 12 ? digits[2..] : null;
        if (digits.StartsWith('0') && digits.Length == 9) return "373" + digits[1..]; // national format
        return digits.Length == 8 ? "373" + digits : digits.Length >= 10 ? digits : null;
    }
}

/// <summary>ADAPTER — Orange's outbound-SMS request / delivery-status API adapted to <see cref="INotificationChannel"/>.</summary>
internal sealed class FakeOrangeSmsAdapter(FakeOrangeSmsApi api, IOptions<NotificationsOptions> options) : INotificationChannel
{
    public NotificationChannel Channel => NotificationChannel.Sms;

    public async Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken = default)
    {
        if (PhoneNumber.ToE164Digits(message.Destination) is not { } digits) return ChannelResult.Rejected($"'{message.Destination}' is not a phone number.");

        var response = await api.SendOutboundAsync(
            new OrangeOutboundSmsRequest($"tel:+{digits}", options.Value.Sms.SenderId, message.Body, message.LogId.ToString("N")), cancellationToken);
        return response.DeliveryStatus switch
        {
            "DeliveredToNetwork" => ChannelResult.Ok($"orange:{response.ResourceUrl}"),
            "ServiceUnavailable" => ChannelResult.Transient($"Orange: {response.PolicyException}"),
            _ => ChannelResult.Rejected($"Orange: {response.PolicyException ?? response.DeliveryStatus}")
        };
    }
}

/// <summary>ADAPTER — Moldcell's positional submit call with numeric codes adapted to <see cref="INotificationChannel"/>.</summary>
internal sealed class FakeMoldcellSmsAdapter(FakeMoldcellSmsClient client, IOptions<NotificationsOptions> options) : INotificationChannel
{
    public NotificationChannel Channel => NotificationChannel.Sms;

    public async Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken = default)
    {
        if (PhoneNumber.ToE164Digits(message.Destination) is not { } digits) return ChannelResult.Rejected($"'{message.Destination}' is not a phone number.");

        var validity = message.Topic == NotificationTopics.Otp ? 10 : 24 * 60;
        var result = await client.SubmitAsync(options.Value.Sms.SenderId, digits, message.Body, validity, cancellationToken);
        return result.Code switch
        {
            0 => ChannelResult.Ok($"moldcell:{result.Ticket}"),
            2 => ChannelResult.Transient($"Moldcell {result.Code}: {result.Text}"),
            _ => ChannelResult.Rejected($"Moldcell {result.Code}: {result.Text}")
        };
    }
}
