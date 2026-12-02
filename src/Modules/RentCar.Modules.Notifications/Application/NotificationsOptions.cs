namespace RentCar.Modules.Notifications.Application;

/// <summary>Section "Notifications". No secrets here: the SMTP password comes from User Secrets (Notifications:Email:Password).</summary>
public sealed class NotificationsOptions
{
    public const string SectionName = "Notifications";

    public EmailOptions Email { get; set; } = new();

    public SmsOptions Sms { get; set; } = new();

    public RetryOptions Retry { get; set; } = new();

    public JobOptions Jobs { get; set; } = new();
}

public sealed class EmailOptions
{
    /// <summary>"Pickup" (Development: each e-mail written as .eml to <see cref="PickupDirectory"/>) or "Smtp".</summary>
    public string Mode { get; set; } = "Pickup";

    public string PickupDirectory { get; set; } = "App_Data/mail";

    public string FromName { get; set; } = "RentCar";

    public string FromAddress { get; set; } = "noreply@rentcar.local";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 25;

    /// <summary>"None", "StartTls", "SslOnConnect" or "Auto".</summary>
    public string Security { get; set; } = "None";

    public string? Username { get; set; }

    public string? Password { get; set; }

    public int TimeoutSeconds { get; set; } = 30;
}

public sealed class SmsOptions
{
    /// <summary>"Orange" or "Moldcell" — which (simulated) provider sends the SMS.</summary>
    public string Provider { get; set; } = "Orange";

    public string SenderId { get; set; } = "RentCar";

    /// <summary>Where the simulated providers drop the messages they "send" (one file each).</summary>
    public string OutboxDirectory { get; set; } = "App_Data/sms";

    public int MaxLength { get; set; } = 480;
}

public sealed class RetryOptions
{
    public int MaxAttempts { get; set; } = 5;

    public int BaseDelaySeconds { get; set; } = 30;

    public int MaxDelayMinutes { get; set; } = 60;

    public int PollSeconds { get; set; } = 30;

    public int BatchSize { get; set; } = 50;
}

public sealed class JobOptions
{
    public int IntervalMinutes { get; set; } = 10;

    /// <summary>An active rental not returned this long after its return time raises the late-return alert.</summary>
    public int LateReturnGraceMinutes { get; set; } = 30;
}
