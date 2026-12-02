using System.Text;

namespace RentCar.Modules.Notifications.Infrastructure.Channels.Sms;

// Two SIMULATED SMS providers with deliberately different APIs (the adaptees). Nothing leaves the machine: each
// "sent" SMS is written as a text file to the outbox folder. Test numbers: ending in 0000 → temporary failure,
// ending in 9999 → number rejected / blacklisted.

/// <summary>Orange-style REST API (GSMA OneAPI-like): request object, "tel:+373…" addresses, delivery status string.</summary>
internal sealed record OrangeOutboundSmsRequest(string Address, string SenderAddress, string Message, string ClientCorrelator);

/// <param name="DeliveryStatus">"DeliveredToNetwork", "DeliveryImpossible" or "ServiceUnavailable".</param>
internal sealed record OrangeOutboundSmsResponse(string DeliveryStatus, string? ResourceUrl, string? PolicyException);

internal sealed class FakeOrangeSmsApi(string outboxDirectory, TimeProvider time)
{
    public async Task<OrangeOutboundSmsResponse> SendOutboundAsync(OrangeOutboundSmsRequest request, CancellationToken cancellationToken = default)
    {
        if (!request.Address.StartsWith("tel:+", StringComparison.Ordinal) || request.Address.Length < 13)
        {
            return new OrangeOutboundSmsResponse("DeliveryImpossible", null, "POL0003: invalid address");
        }

        if (request.Address.EndsWith("0000", StringComparison.Ordinal)) return new OrangeOutboundSmsResponse("ServiceUnavailable", null, "SVC0001: try later");
        if (request.Address.EndsWith("9999", StringComparison.Ordinal)) return new OrangeOutboundSmsResponse("DeliveryImpossible", null, "POL0001: address blacklisted");

        var id = Guid.NewGuid().ToString("N")[..12];
        await SmsOutbox.WriteAsync(outboxDirectory, "orange", id, request.Address[4..], request.SenderAddress, request.Message, time, cancellationToken);
        return new OrangeOutboundSmsResponse("DeliveredToNetwork", $"/smsmessaging/v1/outbound/{request.SenderAddress}/requests/{id}", null);
    }
}

/// <summary>Moldcell-style gateway: positional arguments, digits-only numbers ("373…"), numeric status codes.</summary>
/// <param name="Code">0 = accepted, 2 = temporary error (retry), 4 = invalid number, 7 = number blacklisted.</param>
internal sealed record MoldcellSubmitResult(int Code, string? Ticket, string Text);

internal sealed class FakeMoldcellSmsClient(string outboxDirectory, TimeProvider time)
{
    public async Task<MoldcellSubmitResult> SubmitAsync(string from, string to, string text, int validityMinutes, CancellationToken cancellationToken = default)
    {
        if (to.Length < 11 || !to.All(char.IsAsciiDigit)) return new MoldcellSubmitResult(4, null, "INVALID_DESTINATION");
        if (to.EndsWith("0000", StringComparison.Ordinal)) return new MoldcellSubmitResult(2, null, "SMSC_BUSY");
        if (to.EndsWith("9999", StringComparison.Ordinal)) return new MoldcellSubmitResult(7, null, "BLACKLISTED");

        var ticket = $"MC{time.GetUtcNow():yyMMddHHmmss}{Random.Shared.Next(1000, 9999)}";
        await SmsOutbox.WriteAsync(outboxDirectory, "moldcell", ticket, "+" + to, from, text, time, cancellationToken);
        return new MoldcellSubmitResult(0, ticket, $"ACCEPTED validity={validityMinutes}m");
    }
}

internal static class SmsOutbox
{
    public static async Task WriteAsync(string directory, string provider, string reference, string to, string from, string text, TimeProvider time, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{time.GetUtcNow():yyyyMMdd-HHmmss-fff}-{provider}-{reference}.txt");
        await File.WriteAllTextAsync(path, $"Provider: {provider}\nTo: {to}\nFrom: {from}\nReference: {reference}\n\n{text}\n", new UTF8Encoding(false), cancellationToken);
    }
}
