using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RentCar.Shared.Events;

namespace RentCar.Shared.Outbox;

/// <summary>An integration event waiting to be delivered (one table per module schema).</summary>
public sealed class OutboxMessage
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private OutboxMessage()
    {
        // EF Core
    }

    public Guid Id { get; private set; }

    /// <summary>"Namespace.Type, Assembly" — resolvable with <see cref="System.Type.GetType(string)"/>.</summary>
    public string Type { get; private set; } = null!;

    public string Content { get; private set; } = null!;

    public DateTime OccurredOnUtc { get; private set; }

    public DateTime? ProcessedOnUtc { get; private set; }

    public int Attempts { get; private set; }

    public DateTime NextAttemptAtUtc { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Gave up after the maximum number of attempts; needs a human.</summary>
    public bool IsDeadLettered { get; private set; }

    public static OutboxMessage From(IIntegrationEvent integrationEvent, DateTime utcNow)
    {
        var type = integrationEvent.GetType();
        return new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            Type = $"{type.FullName}, {type.Assembly.GetName().Name}",
            Content = JsonSerializer.Serialize(integrationEvent, type, Json),
            OccurredOnUtc = integrationEvent.OccurredOnUtc,
            NextAttemptAtUtc = utcNow
        };
    }

    public IIntegrationEvent Deserialize()
    {
        var type = System.Type.GetType(Type, throwOnError: true)!;
        return (IIntegrationEvent)(JsonSerializer.Deserialize(Content, type, Json)
            ?? throw new InvalidOperationException($"Outbox message {Id} has empty content."));
    }

    public void MarkProcessed(DateTime utcNow)
    {
        ProcessedOnUtc = utcNow;
        LastError = null;
    }

    /// <summary>Manual retry (Admin): a dead-lettered or waiting message is delivered at the next poll, with a fresh attempt count.</summary>
    public bool Requeue(DateTime utcNow)
    {
        if (ProcessedOnUtc is not null) return false;
        IsDeadLettered = false;
        Attempts = 0;
        NextAttemptAtUtc = utcNow;
        return true;
    }

    /// <summary>Exponential backoff: 2, 4, 8 … seconds, capped; dead-lettered after <paramref name="maxAttempts"/>.</summary>
    public void MarkFailed(string error, DateTime utcNow, int maxAttempts, TimeSpan maxDelay)
    {
        Attempts++;
        LastError = error.Length > 2000 ? error[..2000] : error;

        if (Attempts >= maxAttempts)
        {
            IsDeadLettered = true;
            return;
        }

        var delay = TimeSpan.FromSeconds(Math.Pow(2, Attempts));
        NextAttemptAtUtc = utcNow + (delay < maxDelay ? delay : maxDelay);
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Type).HasMaxLength(300).IsRequired();
        builder.Property(m => m.Content).HasColumnType("jsonb").IsRequired();
        builder.Property(m => m.LastError).HasMaxLength(2000);

        // Pending messages, in delivery order.
        builder.HasIndex(m => new { m.ProcessedOnUtc, m.IsDeadLettered, m.NextAttemptAtUtc });
    }
}
