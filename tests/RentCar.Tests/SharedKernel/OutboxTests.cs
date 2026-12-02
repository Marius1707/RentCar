using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RentCar.Shared.Events;
using RentCar.Shared.Outbox;

namespace RentCar.Tests.SharedKernel;

public sealed class OutboxTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);

    private sealed class InMemoryOutboxStore : IOutboxStore
    {
        public List<OutboxMessage> Messages { get; } = [];

        public int Saves { get; private set; }

        public Task<IReadOnlyList<OutboxMessage>> GetDueAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OutboxMessage>>(Messages
                .Where(m => m.ProcessedOnUtc == null && !m.IsDeadLettered && m.NextAttemptAtUtc <= utcNow)
                .OrderBy(m => m.OccurredOnUtc).Take(batchSize).ToList());

        public Task SaveAsync(CancellationToken cancellationToken)
        {
            Saves++;
            return Task.CompletedTask;
        }
    }

    /// <summary>A handler that fails a configurable number of times before succeeding.</summary>
    private sealed class FlakyHandler : IDomainEventHandler<BookingRentalStartedIntegrationEvent>
    {
        public int FailuresLeft { get; set; }

        public List<BookingRentalStartedIntegrationEvent> Handled { get; } = [];

        public Task HandleAsync(BookingRentalStartedIntegrationEvent e, CancellationToken cancellationToken = default)
        {
            if (FailuresLeft-- > 0) throw new InvalidOperationException("Database temporarily unavailable");
            Handled.Add(e);
            return Task.CompletedTask;
        }
    }

    private readonly InMemoryOutboxStore _store = new();
    private readonly FlakyHandler _handler = new();
    private readonly TestTimeProvider _clock = new(Now);
    private readonly OutboxOptions _options = new() { MaxAttempts = 3, MaxRetryDelaySeconds = 60 };

    private OutboxProcessor Processor()
    {
        var services = new ServiceCollection();
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcherAccessor>();
        services.AddSingleton<IDomainEventHandler<BookingRentalStartedIntegrationEvent>>(_handler);
        return new OutboxProcessor(_store, services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), _clock, _options, NullLogger.Instance);
    }

    private static BookingRentalStartedIntegrationEvent Event() => new(Guid.NewGuid(), Guid.NewGuid(), 12_000, Now);

    [Fact]
    public async Task Message_is_delivered_and_marked_processed()
    {
        var e = Event();
        _store.Messages.Add(OutboxMessage.From(e, Now));

        Assert.Equal(1, await Processor().ProcessAsync());

        Assert.Equal(e, Assert.Single(_handler.Handled));
        Assert.Equal(Now, _store.Messages[0].ProcessedOnUtc);
        Assert.Equal(0, await Processor().ProcessAsync()); // not delivered twice
    }

    [Fact]
    public async Task Failed_delivery_is_retried_after_a_backoff()
    {
        _handler.FailuresLeft = 1;
        _store.Messages.Add(OutboxMessage.From(Event(), Now));

        Assert.Equal(0, await Processor().ProcessAsync());
        var message = _store.Messages[0];
        Assert.Equal(1, message.Attempts);
        Assert.Contains("temporarily unavailable", message.LastError);
        Assert.Equal(Now.AddSeconds(2), message.NextAttemptAtUtc);
        Assert.Null(message.ProcessedOnUtc);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0, await Processor().ProcessAsync()); // still backing off
        Assert.Empty(_handler.Handled);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await Processor().ProcessAsync());
        Assert.Single(_handler.Handled);
        Assert.NotNull(message.ProcessedOnUtc);
    }

    [Fact]
    public async Task Message_is_dead_lettered_after_the_maximum_number_of_attempts()
    {
        _handler.FailuresLeft = int.MaxValue;
        _store.Messages.Add(OutboxMessage.From(Event(), Now));

        for (var i = 0; i < 5; i++)
        {
            await Processor().ProcessAsync();
            _clock.Advance(TimeSpan.FromMinutes(5));
        }

        var message = _store.Messages[0];
        Assert.True(message.IsDeadLettered);
        Assert.Equal(3, message.Attempts);
    }

    [Fact]
    public async Task One_failing_message_does_not_block_the_others()
    {
        _store.Messages.Add(OutboxMessage.From(Event() with { Mileage = -1 }, Now));
        _store.Messages.Add(OutboxMessage.From(Event() with { OccurredOnUtc = Now.AddSeconds(1) }, Now));
        _handler.FailuresLeft = 1; // first one fails

        Assert.Equal(1, await Processor().ProcessAsync());
        Assert.Single(_handler.Handled);
    }

    [Fact]
    public void Events_round_trip_through_json_with_their_lists()
    {
        var e = new BookingRentalCompletedIntegrationEvent(Guid.NewGuid(), Guid.NewGuid(), 1500, true, Now, Guid.NewGuid(), Guid.NewGuid(), "MDL", 1155m,
            Now.AddDays(-3), Now, [new BookingLine("Base", "3 zile × 400.00", 1200m)], [new BookingLine("Fuel", "Combustibil", 150m)]);

        var back = (BookingRentalCompletedIntegrationEvent)OutboxMessage.From(e, Now).Deserialize();

        Assert.Equal(e.BookingId, back.BookingId);
        Assert.Equal(1155m, back.RentalTotal);
        Assert.Equal("3 zile × 400.00", back.PriceLines!.Single().Description);
        Assert.Equal(150m, back.Fees!.Single().Amount);
    }
}

/// <summary>Exposes Shared's internal dispatcher to the test container.</summary>
internal sealed class DomainEventDispatcherAccessor(IServiceProvider services) : IDomainEventDispatcher
{
    private readonly IDomainEventDispatcher _inner = new DomainEventDispatcher(services);

    public Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default) =>
        _inner.DispatchAsync(domainEvents, cancellationToken);
}
