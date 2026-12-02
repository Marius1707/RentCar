using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Application.Commands;
using RentCar.Modules.Bookings.Application.Validation;
using RentCar.Modules.Bookings.Domain;
using RentCar.Shared.Results;

namespace RentCar.Tests.Booking;

/// <summary>In-memory repository with the same overlap semantics as the SQL query / exclusion constraint.</summary>
internal sealed class InMemoryBookingRepository : IBookingRepository
{
    public List<Modules.Bookings.Domain.Booking> Bookings { get; } = [];

    public List<BookingPolicy> Policies { get; } = [];

    public List<BookingAuditEntry> Audit { get; } = [];

    public int Saves { get; private set; }

    public Task<Modules.Bookings.Domain.Booking?> GetAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Bookings.FirstOrDefault(b => b.Id == id));

    public void Add(Modules.Bookings.Domain.Booking booking) => Bookings.Add(booking);

    public Task<bool> HasOverlapAsync(Guid vehicleId, DateTime from, DateTime until, Guid? excludeBookingId, CancellationToken ct = default) =>
        Task.FromResult(Bookings.Any(b => b.VehicleId == vehicleId && BookingStatuses.Blocking.Contains(b.Status) && b.Id != excludeBookingId
                                          && b.PickupAt < until && b.BlockedUntil > from));

    public Task<IReadOnlyList<Modules.Bookings.Domain.Booking>> ListBlockingForVehicleAsync(Guid vehicleId, DateTime from, DateTime until, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Modules.Bookings.Domain.Booking>>(Bookings
            .Where(b => b.VehicleId == vehicleId && BookingStatuses.Blocking.Contains(b.Status) && b.PickupAt < until && b.BlockedUntil > from)
            .OrderBy(b => b.PickupAt).ToList());

    public Task<IReadOnlyList<BlockedInterval>> ListBlockedIntervalsAsync(IReadOnlyCollection<Guid> vehicleIds, DateTime from, DateTime until, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<BlockedInterval>>(Bookings
            .Where(b => vehicleIds.Contains(b.VehicleId) && BookingStatuses.Blocking.Contains(b.Status) && b.PickupAt < until && b.BlockedUntil > from)
            .Select(b => new BlockedInterval(b.VehicleId, b.PickupAt, b.BlockedUntil)).ToList());

    public Task<IReadOnlyList<Modules.Bookings.Domain.Booking>> ListByCustomerAsync(Guid customerId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Modules.Bookings.Domain.Booking>>(Bookings.Where(b => b.CustomerId == customerId).ToList());

    public Task<(IReadOnlyList<Modules.Bookings.Domain.Booking> Items, int TotalCount)> ListAsync(OperatorBookingQuery query, DateTime utcNow, BookingTextMatch? text = null, CancellationToken ct = default)
    {
        var applied = OperatorBookingFilter.Apply(Bookings.AsQueryable(), query, utcNow, text);
        var filtered = (query.NewestFirst ? applied.OrderByDescending(b => b.PickupAt) : applied.OrderBy(b => b.PickupAt)).ToList();
        return Task.FromResult<(IReadOnlyList<Modules.Bookings.Domain.Booking>, int)>((filtered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList(), filtered.Count));
    }

    public Task<IReadOnlyList<Modules.Bookings.Domain.Booking>> ListExpiredHoldsAsync(DateTime utcNow, int max, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Modules.Bookings.Domain.Booking>>(Bookings.Where(b => b.Status == BookingStatus.Held && b.HoldExpiresAt <= utcNow).Take(max).ToList());

    public Task<BookingPolicy?> GetPolicyAsync(Guid partnerId, CancellationToken ct = default) => Task.FromResult(Policies.FirstOrDefault(p => p.PartnerId == partnerId));

    public void AddPolicy(BookingPolicy policy) => Policies.Add(policy);

    public void AddAudit(BookingAuditEntry entry) => Audit.Add(entry);

    public Task<IReadOnlyList<BookingAuditEntry>> ListAuditAsync(Guid bookingId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<BookingAuditEntry>>(Audit.Where(a => a.BookingId == bookingId).ToList());

    public Task<(IReadOnlyList<BookingAuditEntry> Items, int TotalCount)> SearchAuditAsync(AuditSearchQuery query, CancellationToken ct = default)
    {
        var all = query.Apply(Audit.AsQueryable()).OrderByDescending(a => a.PerformedAt).ToList();
        return Task.FromResult<(IReadOnlyList<BookingAuditEntry>, int)>((all.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList(), all.Count));
    }

    public Task<BookingAuditEntry?> GetLastExecutionAsync(Guid bookingId, CancellationToken ct = default) =>
        Task.FromResult(Audit.LastOrDefault(a => a.BookingId == bookingId && a.Kind == AuditEntryKind.Execute && a.Succeeded));

    public Task<Result> SaveChangesAsync(CancellationToken ct = default)
    {
        Saves++;
        return Task.FromResult(Result.Success());
    }
}

/// <summary>Booking module wired with an in-memory repository and substitutes for the other modules' contracts.</summary>
internal sealed class BookingTestHarness
{
    public static readonly DateTime Now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
    public static readonly Guid PartnerId = Guid.Parse("0193a1b2-0000-7000-8000-0000000000aa");
    public static readonly Guid LocationId = Guid.Parse("0193a1b2-0000-7000-8000-0000000000bb");
    public static readonly Guid CustomerId = Guid.Parse("0193a1b2-0000-7000-8000-0000000000cc");
    public static readonly Guid OperatorId = Guid.Parse("0193a1b2-0000-7000-8000-0000000000dd");

    public BookingTestHarness()
    {
        Clock = new TestTimeProvider(Now);
        CurrentUser = new TestCurrentUser(Shared.Auth.UserRole.Operator, PartnerId, OperatorId);

        Fleet.GetInvalidMandatoryDocumentsAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<string>>([]));
        Fleet.GetVehicleAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(c => Vehicle(c.Arg<Guid>()));
        Fleet.SearchVehiclesAsync(Arg.Any<FleetVehicleSearch>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<FleetVehicleInfo>>([]));
        Customers.GetCustomerAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Customer());
        Payments.CanCoverDepositAsync(default, default, default!).ReturnsForAnyArgs(true);
        Payments.ChargeAsync(default!).ReturnsForAnyArgs(c => Result.Success(new PaymentReceipt(Guid.NewGuid(), c.Arg<ChargeRequest>()?.Amount ?? 0m, "MDL", PaymentOutcome.Completed)));
        Payments.PreAuthorizeDepositAsync(default!).ReturnsForAnyArgs(c => Result.Success(new DepositHold(Guid.NewGuid(), c.Arg<DepositRequest>()?.Amount ?? 0m, "MDL")));
        Payments.CaptureDepositAsync(default, default, default!).ReturnsForAnyArgs(Result.Success());
        Payments.ReleaseDepositAsync(default).ReturnsForAnyArgs(Result.Success());
        Payments.RefundAsync(default, default, default!, default!).ReturnsForAnyArgs(Result.Success());
        Pricing.QuoteAsync(default!).ReturnsForAnyArgs(Result.Success(new PriceQuoteResult("MDL", 400m, 1000m, 0m, "Seasonal(DailyTiered)",
            [new PriceQuoteLine("Base", "1 zi × 400.00", 400m), new PriceQuoteLine("Deposit", "Garanție", 1000m)])));

        Policies = new BookingPolicyProvider(Repository);
        LocalClock = TestClocks.Chisinau(Clock);
        Availability = new AvailabilityService(Repository, Fleet, Policies, LocalClock);
        var vehicleValidator = new VehicleBookingValidator(BookingValidationChain.Link(new VehicleAvailabilityHandler(Availability), new VehicleDocumentsHandler(Fleet, LocalClock)));
        Deps = new BookingCommandDependencies(Payments, Pricing, Customers, Fleet, vehicleValidator, Availability, Policies, CurrentUser, Clock);
        Factory = new BookingCommandFactory(Deps);
        Invoker = new BookingCommandInvoker(Repository, Factory, Deps);
    }

    public InMemoryBookingRepository Repository { get; } = new();
    public IFleetDirectory Fleet { get; } = Substitute.For<IFleetDirectory>();
    public ICustomerDirectory Customers { get; } = Substitute.For<ICustomerDirectory>();
    public IPaymentService Payments { get; } = Substitute.For<IPaymentService>();
    public IPriceQuoteProvider Pricing { get; } = Substitute.For<IPriceQuoteProvider>();
    public TestTimeProvider Clock { get; }
    public Shared.Time.IClock LocalClock { get; }
    public TestCurrentUser CurrentUser { get; }
    public BookingPolicyProvider Policies { get; }
    public AvailabilityService Availability { get; }
    public BookingCommandDependencies Deps { get; }
    public BookingCommandFactory Factory { get; }
    public BookingCommandInvoker Invoker { get; }

    public static FleetVehicleInfo Vehicle(Guid id, VehicleClass vehicleClass = VehicleClass.Compact, bool operational = true) =>
        new(id, PartnerId, LocationId, "ABC 123", "Skoda", "Octavia", vehicleClass, 5, true, IsOperational: operational);

    public static CustomerInfo Customer(
        int age = 30,
        int licenseYears = 5,
        string category = "B",
        CustomerVerificationStatus status = CustomerVerificationStatus.Approved,
        bool blacklisted = false,
        DateTime? on = null)
    {
        var date = DateOnly.FromDateTime(on ?? Now.AddDays(3));
        return new CustomerInfo(CustomerId, "ion@example.md", "Ion Popescu", date.AddYears(-age), date.AddYears(-licenseYears), category, status, blacklisted, blacklisted ? "Unpaid damage" : null);
    }

    /// <summary>A booking driven through valid transitions into <paramref name="status"/>; pickup in 3 days, 3-day rental.</summary>
    public Modules.Bookings.Domain.Booking BookingIn(BookingStatus status, Guid? vehicleId = null, DateTime? pickupAt = null, int days = 3, PaymentMethod method = PaymentMethod.Card)
    {
        var pickup = pickupAt ?? Now.AddDays(3);
        var booking = Modules.Bookings.Domain.Booking.CreateDraft(CustomerId, PartnerId, vehicleId ?? Guid.NewGuid(), VehicleClass.Compact, LocationId, LocationId,
            pickup, pickup.AddDays(days), [], null);
        booking.ApplyQuote("MDL", 1200m, 1000m, [new BookingPriceLine("Base", "3 zile × 400.00", 1200m)]);

        if (status == BookingStatus.Draft) return Done(booking);
        Ok(booking.Hold(Now, 15, 120));
        if (status == BookingStatus.Held) return Done(booking);
        if (status == BookingStatus.Expired) { Ok(booking.Expire(Now.AddMinutes(16))); return Done(booking); }
        if (status == BookingStatus.Cancelled) { Ok(booking.Cancel("test", 0, 0, Now)); return Done(booking); }

        Ok(booking.MarkPaid(Guid.NewGuid(), 1200m, method, Now));
        if (status == BookingStatus.PendingConfirmation) return Done(booking);
        if (status == BookingStatus.Rejected) { Ok(booking.Reject("test", 1200m, Now)); return Done(booking); }

        Ok(booking.Confirm(OperatorId, Now));
        if (status == BookingStatus.Confirmed) return Done(booking);
        if (status == BookingStatus.NoShow) { Ok(booking.MarkNoShow(30, 1200m, 0, pickup.AddHours(1))); return Done(booking); }

        Ok(booking.Start(new RentalContractInfo(Guid.NewGuid(), "CTR-1"), Guid.NewGuid(), Report(1000, 100), pickup));
        if (status == BookingStatus.Active) return Done(booking);

        Ok(booking.Complete(Report(1500, 100), [], pickup.AddDays(days)));
        return Done(booking);

        Modules.Bookings.Domain.Booking Done(Modules.Bookings.Domain.Booking b)
        {
            Assert.Equal(status, b.Status);
            b.ClearDomainEvents();
            return b;
        }
    }

    public Modules.Bookings.Domain.Booking Store(Modules.Bookings.Domain.Booking booking)
    {
        Repository.Add(booking);
        return booking;
    }

    public static InspectionReport Report(int mileage, int fuel, bool clean = true, params DamageFinding[] damages) =>
        new(Guid.NewGuid(), new VehicleCondition(mileage, fuel, clean, null), damages);

    private static void Ok(Result result) => Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);

    public static NullLogger<T> Log<T>() => NullLogger<T>.Instance;
}
