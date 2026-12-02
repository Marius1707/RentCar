using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using RentCar.Shared.Api;
using RentCar.Shared.Health;
using RentCar.Shared.Jobs;
using RentCar.Shared.Outbox;

namespace RentCar.Tests.SharedKernel;

public sealed class HealthCheckTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FakeOutbox(string module, OutboxStats stats, params int[] deliveries) : IOutboxRegistration
    {
        private readonly Queue<int> _deliveries = new(deliveries);

        public string Module => module;

        public int Drains { get; private set; }

        public Task<IReadOnlyList<OutboxMessageDto>> ListAsync(bool deadLettered, int take = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OutboxMessageDto>>([]);

        public Task<bool> RetryAsync(Guid messageId, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<int> RetryDeadLetteredAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);

        public Task<int> DrainAsync(CancellationToken cancellationToken = default)
        {
            Drains++;
            return Task.FromResult(_deliveries.Count > 0 ? _deliveries.Dequeue() : 0);
        }

        public Task<OutboxStats> GetStatsAsync(CancellationToken cancellationToken = default) => Task.FromResult(stats);
    }

    [Fact]
    public async Task Outbox_is_degraded_by_dead_letters_or_an_old_pending_message()
    {
        var time = new TestTimeProvider(Now);
        var healthy = new OutboxHealthCheck([new FakeOutbox("Booking", new OutboxStats("Booking", 2, 0, Now.AddSeconds(-5)))], time);
        var stuck = new OutboxHealthCheck([new FakeOutbox("Fleet", new OutboxStats("Fleet", 1, 0, Now.AddMinutes(-6)))], time);
        var dead = new OutboxHealthCheck([new FakeOutbox("Payments", new OutboxStats("Payments", 0, 3, null))], time);

        Assert.Equal(HealthStatus.Healthy, (await healthy.CheckHealthAsync(new HealthCheckContext())).Status);
        Assert.Contains("Fleet: pending since", (await stuck.CheckHealthAsync(new HealthCheckContext())).Description);
        var deadResult = await dead.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Degraded, deadResult.Status);
        Assert.Contains("Payments: 3 dead-lettered", deadResult.Description);
    }

    [Fact]
    public async Task Jobs_are_degraded_when_one_stops_beating_or_fails()
    {
        var time = new TestTimeProvider(Now);
        var jobs = new JobMonitor(time);
        jobs.Beat("outbox:Booking", TimeSpan.FromSeconds(2));
        jobs.Beat("maintenance:alerts", TimeSpan.FromHours(24));
        var check = new JobsHealthCheck(jobs, time);

        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);

        time.Advance(TimeSpan.FromSeconds(10)); // the outbox job should have run 5 times
        Assert.Contains("outbox:Booking: no run since", (await check.CheckHealthAsync(new HealthCheckContext())).Description);

        jobs.Beat("outbox:Booking", TimeSpan.FromSeconds(2));
        jobs.Beat("maintenance:alerts", TimeSpan.FromHours(24), "database timeout");
        var failed = await check.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Degraded, failed.Status);
        Assert.Contains("maintenance:alerts: database timeout", failed.Description);
    }

    [Fact]
    public async Task The_drainer_repeats_until_no_module_has_anything_left()
    {
        // Booking delivers 3, which make Fleet deliver 2 in the next round, then nothing.
        var booking = new FakeOutbox("Booking", new OutboxStats("Booking", 0, 0, null), 3, 0, 0);
        var fleet = new FakeOutbox("Fleet", new OutboxStats("Fleet", 0, 0, null), 0, 2, 0);

        var delivered = await new OutboxDrainer([booking, fleet]).DrainAllAsync();

        Assert.Equal(5, delivered);
        Assert.Equal(3, booking.Drains);
    }
}

public sealed class HttpPipelineTests
{
    public sealed record Sample(string Name, int Age);

    private sealed class SampleValidator : AbstractValidator<Sample>
    {
        public SampleValidator()
        {
            RuleFor(x => x.Name).NotEmpty();
            RuleFor(x => x.Age).InclusiveBetween(18, 120);
        }
    }

    private static ActionExecutingContext Executing(object argument, IServiceProvider services)
    {
        var http = new DefaultHttpContext { RequestServices = services };
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        return new ActionExecutingContext(action, [], new Dictionary<string, object?> { ["request"] = argument }, controller: new object());
    }

    [Fact]
    public async Task Any_request_with_a_validator_is_answered_400_in_the_unified_shape()
    {
        var services = new ServiceCollection().AddScoped<IValidator<Sample>, SampleValidator>().BuildServiceProvider();
        var context = Executing(new Sample("", 12), services);
        var called = false;

        await new FluentValidationActionFilter().OnActionExecutionAsync(context, () => { called = true; return Task.FromResult<ActionExecutedContext>(null!); });

        Assert.False(called);
        var result = Assert.IsType<ObjectResult>(context.Result);
        var problem = Assert.IsType<ValidationProblemDetails>(result.Value);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("Validation", problem.Title);
        Assert.Equal(["Age", "Name"], problem.Errors.Keys.Order());
    }

    [Fact]
    public async Task A_valid_request_or_one_without_validator_goes_on()
    {
        var services = new ServiceCollection().AddScoped<IValidator<Sample>, SampleValidator>().BuildServiceProvider();
        var calls = 0;

        await new FluentValidationActionFilter().OnActionExecutionAsync(Executing(new Sample("Ana", 30), services), () => { calls++; return Task.FromResult<ActionExecutedContext>(null!); });
        await new FluentValidationActionFilter().OnActionExecutionAsync(Executing(Guid.NewGuid(), services), () => { calls++; return Task.FromResult<ActionExecutedContext>(null!); });

        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("abc-123", "abc-123")]
    [InlineData("bad id with spaces", null)]
    [InlineData("", null)]
    public async Task The_correlation_id_is_taken_from_the_header_when_sane_or_generated(string header, string? expected)
    {
        var http = new DefaultHttpContext();
        if (header.Length > 0) http.Request.Headers[CorrelationIdMiddleware.HeaderName] = header;
        string? seen = null;

        await new CorrelationIdMiddleware(ctx => { seen = ctx.TraceIdentifier; return Task.CompletedTask; }, NullLogger<CorrelationIdMiddleware>.Instance).InvokeAsync(http);

        Assert.False(string.IsNullOrEmpty(seen));
        if (expected is not null) Assert.Equal(expected, seen);
        else Assert.NotEqual(header, seen);
    }

    private sealed class CapturingProblemDetails : IProblemDetailsService
    {
        public ProblemDetails? Written { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            Written = context.ProblemDetails;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            Written = context.ProblemDetails;
            return ValueTask.FromResult(true);
        }
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "RentCar";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Fact]
    public async Task Unhandled_exceptions_become_problem_details_without_internals_in_production()
    {
        var writer = new CapturingProblemDetails();
        var handler = new GlobalExceptionHandler(writer, new Env("Production"), NullLogger<GlobalExceptionHandler>.Instance);

        var concurrency = new DefaultHttpContext();
        await handler.TryHandleAsync(concurrency, new DbUpdateConcurrencyException("row changed"), default);
        Assert.Equal(409, concurrency.Response.StatusCode);
        Assert.Equal("Concurrency", writer.Written!.Title);

        var crash = new DefaultHttpContext();
        await handler.TryHandleAsync(crash, new InvalidOperationException("connection string leaked here"), default);
        Assert.Equal(500, crash.Response.StatusCode);
        Assert.DoesNotContain("leaked", writer.Written!.Detail);
        Assert.False(writer.Written.Extensions.ContainsKey("exception"));
    }

    [Fact]
    public void Every_problem_gets_type_instance_and_correlation_id()
    {
        var http = new DefaultHttpContext { TraceIdentifier = "corr-1" };
        http.Request.Path = "/api/booking/bookings";
        var problem = new ProblemDetails { Status = 409 };

        ProblemDetailsEnrichment.Enrich(problem, http);

        Assert.Equal("/api/booking/bookings", problem.Instance);
        Assert.EndsWith("section-15.5.10", problem.Type);
        Assert.Equal("corr-1", problem.Extensions["correlationId"]);
    }
}
