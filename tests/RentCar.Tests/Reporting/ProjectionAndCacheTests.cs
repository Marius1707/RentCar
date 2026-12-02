using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RentCar.Modules.Reporting.Application;
using RentCar.Modules.Reporting.Application.Dashboard;
using RentCar.Modules.Reporting.Application.Projections;
using RentCar.Modules.Reporting.Domain.ReadModel;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using static RentCar.Tests.Reporting.ReportingHarness;

namespace RentCar.Tests.Reporting;

/// <summary>Projections of the integration events: idempotent (at-least-once delivery), order-safe, rebuildable.</summary>
public sealed class ProjectionTests
{
    private readonly ReportingHarness _h = new();
    private readonly Guid _bookingId = Guid.NewGuid();
    private readonly Guid _vehicleId = Guid.NewGuid();

    private BookingStatusChangedIntegrationEvent Status(string from, string to, DateTime at, decimal paid = 0m, decimal refunded = 0m) =>
        new(_bookingId, PartnerA, CustomerId, _vehicleId, from, to, null, _h.Local(12, 5, 10), _h.Local(12, 7, 10), 1300m, "MDL", at,
            "Economy", LocationA, LocationA, paid, refunded);

    /// <summary>Delivers an event twice, as the outbox may.</summary>
    private async Task Twice<T>(Func<T, CancellationToken, Task> handle, T e)
    {
        await handle(e, default);
        await handle(e, default);
    }

    [Fact]
    public async Task A_booking_lifecycle_delivered_twice_gives_the_same_read_model()
    {
        var p = _h.Projector;
        var t = _h.Local(11, 20, 10);
        await Twice<BookingStatusChangedIntegrationEvent>(p.HandleAsync, Status("Draft", "Held", t));
        await Twice<BookingStatusChangedIntegrationEvent>(p.HandleAsync, Status("Held", "PendingConfirmation", t.AddMinutes(5), paid: 1300m));
        await Twice<BookingConfirmedIntegrationEvent>(p.HandleAsync, new(_bookingId, PartnerA, CustomerId, _vehicleId, LocationA, LocationA, _h.Local(12, 5, 10), _h.Local(12, 7, 10),
            "MDL", 1300m, 500m, [new("Base", "2 zile", 1000m), new("Extra", "GPS", 300m, "Gps")], [new(ExtraType.Gps, 1)], t.AddHours(1)));
        await Twice<BookingStatusChangedIntegrationEvent>(p.HandleAsync, Status("PendingConfirmation", "Confirmed", t.AddHours(1), paid: 1300m));
        await Twice<BookingStatusChangedIntegrationEvent>(p.HandleAsync, Status("Confirmed", "Active", _h.Local(12, 5, 10), paid: 1300m));
        await Twice<BookingRentalCompletedIntegrationEvent>(p.HandleAsync, new(_bookingId, _vehicleId, 12_000, true, _h.Local(12, 7, 9), PartnerA, CustomerId, "MDL", 1300m,
            _h.Local(12, 5, 10), _h.Local(12, 7, 10), [new("Base", "2 zile", 1000m), new("Extra", "GPS", 300m, "Gps")], [new("Fuel", "Combustibil", 150m)]));
        await Twice<BookingStatusChangedIntegrationEvent>(p.HandleAsync, Status("Active", "Completed", _h.Local(12, 7, 9), paid: 1300m));

        var booking = Assert.Single(_h.Store.BookingList);
        Assert.Equal("Completed", booking.Status);
        Assert.Equal(VehicleClass.Economy, booking.VehicleClass);
        Assert.Equal(LocationA, booking.PickupLocationId);
        Assert.Equal(_h.Local(12, 7, 9), booking.ClosedAt);
        Assert.Equal(_h.Local(12, 5, 10), booking.StartedAt);
        Assert.Equal(300m, booking.ExtrasAmount);
        Assert.Equal(150m, booking.FeesAmount);
        Assert.Equal([new BookingExtraFact("Gps", 1, 300m)], booking.Extras);
        Assert.Equal(7, _h.Store.Saves); // one save per distinct event, none for the repeats
    }

    [Fact]
    public async Task An_older_status_delivered_late_does_not_go_back()
    {
        await _h.Projector.HandleAsync(Status("Confirmed", "Active", _h.Local(11, 20, 12)));
        await _h.Projector.HandleAsync(Status("PendingConfirmation", "Confirmed", _h.Local(11, 20, 10)));

        Assert.Equal("Active", Assert.Single(_h.Store.BookingList).Status);
    }

    [Fact]
    public async Task Cancellation_records_the_refund_and_the_penalty_once()
    {
        await _h.Projector.HandleAsync(Status("Held", "PendingConfirmation", _h.Local(11, 20, 10), paid: 1300m));
        var penalty = new BookingPenaltyChargedIntegrationEvent(_bookingId, PartnerA, CustomerId, "CancellationPenalty", "Penalizare", 260m, "MDL", _h.Local(11, 21, 10));
        await Twice<BookingPenaltyChargedIntegrationEvent>(_h.Projector.HandleAsync, penalty);
        await _h.Projector.HandleAsync(Status("PendingConfirmation", "Cancelled", _h.Local(11, 21, 10), paid: 1300m, refunded: 1040m));

        var booking = Assert.Single(_h.Store.BookingList);
        Assert.Equal(260m, booking.PenaltyAmount);
        Assert.Equal(1040m, booking.RefundedAmount);
        Assert.Equal(260m, Modules.Reporting.Domain.Calculations.RevenueCalculator.ForBooking(booking).Net);
    }

    [Fact]
    public async Task Money_vehicle_history_invoices_and_work_orders_are_stored_once()
    {
        var p = _h.Projector;
        await Twice<PaymentSettledIntegrationEvent>(p.HandleAsync, new(Guid.NewGuid(), _bookingId, PartnerA, CustomerId, 1300m, "MDL", "Card", _h.Local(11, 20)));
        await Twice<RefundSettledIntegrationEvent>(p.HandleAsync, new(Guid.NewGuid(), Guid.NewGuid(), _bookingId, PartnerA, 300m, "MDL", "Undo", _h.Local(11, 21)));
        await Twice<DepositReleasedIntegrationEvent>(p.HandleAsync, new(Guid.NewGuid(), _bookingId, PartnerA, CustomerId, 350m, 150m, "MDL", _h.Local(11, 22)));
        await Twice<DepositReleasedIntegrationEvent>(p.HandleAsync, new(Guid.NewGuid(), _bookingId, PartnerA, CustomerId, 500m, 0m, "MDL", _h.Local(11, 22))); // nothing kept
        await Twice<InvoiceIssuedIntegrationEvent>(p.HandleAsync, new(Guid.NewGuid(), PartnerA, CustomerId, null, _bookingId, "A-2026-1", "Rental", 1300m, "MDL", null, _h.Local(11, 22)));
        await Twice<WorkOrderClosedIntegrationEvent>(p.HandleAsync, new(Guid.NewGuid(), "WO-1", PartnerA, _vehicleId, "Repair", "Frâne", 900m, "MDL", _h.Local(11, 23)));
        _h.AddVehicle(_vehicleId);
        await Twice<VehicleStatusChangedIntegrationEvent>(p.HandleAsync, new(_vehicleId, PartnerA, "Available", "InService", "Revizie", _h.Local(11, 23)));
        await Twice<VehicleDocumentAddedIntegrationEvent>(p.HandleAsync, new(_vehicleId, PartnerA, "RCA", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), _h.Local(11, 23)));
        await p.HandleAsync(new VehicleDocumentAddedIntegrationEvent(_vehicleId, PartnerA, "RCA", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), _h.Local(11, 24))); // older one, late

        Assert.Equal([1300m, -300m, 150m], _h.Store.CashList.Select(c => c.SignedAmount));
        Assert.Single(_h.Store.InvoiceList);
        Assert.Single(_h.Store.WorkOrderList);
        Assert.Single(_h.Store.StatusChangeList);
        Assert.Equal("InService", _h.Store.VehicleList.Single().Status);
        Assert.Equal(new DateOnly(2026, 12, 31), Assert.Single(_h.Store.DocumentList).ExpiresOn);
    }

    [Fact]
    public async Task Damage_case_from_open_to_charged_with_the_client_taken_from_the_booking()
    {
        await _h.Projector.HandleAsync(Status("Draft", "Held", _h.Local(11, 20)));
        var caseId = Guid.NewGuid();
        var opened = new DamageCaseOpenedIntegrationEvent(caseId, PartnerA, _vehicleId, _bookingId, "Ușă", 3, 600m, "MDL", false, _h.Local(11, 25)); // old shape: no customer
        await Twice<DamageCaseOpenedIntegrationEvent>(_h.Projector.HandleAsync, opened);
        await Twice<DamageCaseEstimatedIntegrationEvent>(_h.Projector.HandleAsync, new(caseId, PartnerA, _vehicleId, "Ușă", 700m, "MDL", _h.Local(11, 25, 12)));
        await Twice<DamageCaseApprovedIntegrationEvent>(_h.Projector.HandleAsync, new(caseId, PartnerA, _vehicleId, _bookingId, "Ușă", 3, 650m, "MDL", _h.Local(11, 25, 14)));
        await Twice<DamageCaseClosedIntegrationEvent>(_h.Projector.HandleAsync, new(caseId, PartnerA, _vehicleId, _bookingId, "Charged", 650m, "MDL", _h.Local(11, 26)));

        var damage = Assert.Single(_h.Store.DamageList);
        Assert.Equal(CustomerId, damage.CustomerId);
        Assert.Equal("Charged", damage.Status);
        Assert.Equal(650m, damage.Cost);
        Assert.Equal(650m, damage.Recovered);
    }

    [Fact]
    public async Task Only_a_change_invalidates_the_cache_of_its_company()
    {
        var e = new PaymentSettledIntegrationEvent(Guid.NewGuid(), _bookingId, PartnerA, CustomerId, 100m, "MDL", "Card", _h.Local(11, 20));
        var (a, b, all) = (_h.Cache.VersionOf(PartnerA), _h.Cache.VersionOf(PartnerB), _h.Cache.VersionOf(null));

        await _h.Projector.HandleAsync(e);
        var (a1, b1, all1) = (_h.Cache.VersionOf(PartnerA), _h.Cache.VersionOf(PartnerB), _h.Cache.VersionOf(null));
        await _h.Projector.HandleAsync(e); // repeat: nothing changed

        Assert.NotEqual(a, a1);
        Assert.NotEqual(all, all1); // the global view includes company A
        Assert.Equal(b, b1);
        Assert.Equal(a1, _h.Cache.VersionOf(PartnerA));
    }

    [Fact]
    public async Task An_unknown_booking_in_an_old_event_is_skipped_for_the_rebuild()
    {
        await _h.Projector.HandleAsync(new BookingRentalCompletedIntegrationEvent(_bookingId, _vehicleId, 1000, true, _h.Local(11, 20)));
        await _h.Projector.HandleAsync(new BookingExtendedIntegrationEvent(_bookingId, _h.Local(11, 20), _h.Local(11, 21), 100m, 1100m, "MDL", [], false, _h.Local(11, 20)));

        Assert.Empty(_h.Store.BookingList);
    }

    [Fact]
    public async Task Rebuild_replaces_the_projections_with_the_owners_data_and_keeps_the_status_history()
    {
        _h.AddVehicle(registration: "OLD"); // stale row
        _h.Store.StatusChangeList.Add(VehicleStatusChange.From(new VehicleStatusChangedIntegrationEvent(_vehicleId, PartnerA, "Available", "InService", null, _h.Local(11, 1))));

        var fleet = Substitute.For<IFleetReportingSource>();
        fleet.ListVehiclesAsync().ReturnsForAnyArgs([new VehicleSnapshot(_vehicleId, PartnerA, LocationA, VehicleClass.Suv, "NEW 1", "Kia", "Sportage", "Available", _h.Local(1, 1), null)]);
        fleet.ListLatestDocumentsAsync().ReturnsForAnyArgs([new VehicleDocumentSnapshot(_vehicleId, PartnerA, "ITP", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 1))]);
        var bookings = Substitute.For<IBookingReportingSource>();
        bookings.ListBookingsAsync().ReturnsForAnyArgs([new BookingSnapshot(_bookingId, PartnerA, CustomerId, _vehicleId, VehicleClass.Suv, LocationA, LocationA,
            _h.Local(11, 2), _h.Local(11, 4), "Completed", _h.Local(10, 30), _h.Local(11, 4), _h.Local(10, 31), _h.Local(11, 2), _h.Local(11, 4), "MDL", 900m, 900m, 0m,
            [new("Base", "2 zile", 900m)], [], [])]);
        var payments = Substitute.For<IPaymentReportingSource>();
        payments.ListCashMovementsAsync().ReturnsForAnyArgs([new CashMovementSnapshot(Guid.NewGuid(), CashMovementKinds.Payment, _bookingId, PartnerA, 900m, "MDL", "Card", _h.Local(10, 30))]);
        payments.ListInvoicesAsync().ReturnsForAnyArgs([]);
        var damages = Substitute.For<IDamageReportingSource>();
        damages.ListDamageCasesAsync().ReturnsForAnyArgs([new DamageCaseSnapshot(Guid.NewGuid(), PartnerA, _vehicleId, _bookingId, null, "x", 2, false, "Open", 100m, null, null, 0m, "MDL", _h.Local(11, 4), null, null)]);
        var maintenance = Substitute.For<IMaintenanceReportingSource>();
        maintenance.ListClosedWorkOrdersAsync().ReturnsForAnyArgs([]);
        var version = _h.Cache.VersionOf(null);

        var rebuilder = new ProjectionRebuilder(_h.Store, fleet, bookings, payments, damages, maintenance, _h.Cache, _h.Clock, NullLogger<ProjectionRebuilder>.Instance);
        var result = await rebuilder.RebuildAsync();

        Assert.Equal((1, 1, 1, 1), (result.Bookings, result.Vehicles, result.CashMovements, result.DamageCases));
        Assert.Equal("NEW 1", Assert.Single(_h.Store.VehicleList).RegistrationNumber);
        Assert.Equal(900m, Modules.Reporting.Domain.Calculations.RevenueCalculator.ForBooking(Assert.Single(_h.Store.BookingList)).Net);
        Assert.Equal(CustomerId, Assert.Single(_h.Store.DamageList).CustomerId); // from the booking
        Assert.Single(_h.Store.StatusChangeList);                                // history kept
        Assert.NotEqual(version, _h.Cache.VersionOf(null));                      // everything invalidated

        await rebuilder.RebuildAsync();                                          // rebuilding again: same result
        Assert.Single(_h.Store.BookingList);
    }
}

/// <summary>PROXY with cache over the dashboard: hits, invalidation by events, scopes.</summary>
public sealed class CachingReportProxyTests
{
    private readonly ReportingHarness _h = new();

    /// <summary>The real subject, replaced by a counter (fresh objects on every computation).</summary>
    private sealed class CountingDashboard : IDashboardService
    {
        public List<Guid?> KpiCalls { get; } = [];
        public List<SeriesQuery> SeriesCalls { get; } = [];

        public Task<DashboardKpis> GetKpisAsync(Guid? partnerId, CancellationToken cancellationToken = default)
        {
            KpiCalls.Add(partnerId);
            return Task.FromResult(new DashboardKpis(partnerId, "MDL", 0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, DateTime.UtcNow));
        }

        public Task<DashboardSeries> GetSeriesAsync(SeriesQuery query, CancellationToken cancellationToken = default)
        {
            SeriesCalls.Add(query);
            return Task.FromResult(new DashboardSeries(query.PartnerId, query.Metric, default, default, default, [], DateTime.UtcNow));
        }

        public int Kpis(Guid? partnerId) => KpiCalls.Count(p => p == partnerId);
    }

    private (CountingDashboard Inner, CachingReportProxy Proxy) Proxy()
    {
        var inner = new CountingDashboard();
        return (inner, _h.CachingProxy(inner));
    }

    [Fact]
    public async Task A_repeated_request_is_served_from_the_cache()
    {
        var (inner, proxy) = Proxy();

        var first = await proxy.GetKpisAsync(PartnerA);
        var second = await proxy.GetKpisAsync(PartnerA);

        Assert.Same(first, second);
        Assert.Equal(1, inner.Kpis(PartnerA));
    }

    [Fact]
    public async Task An_event_of_a_company_invalidates_that_company_and_the_global_view_only()
    {
        var (inner, proxy) = Proxy();
        await proxy.GetKpisAsync(PartnerA);
        await proxy.GetKpisAsync(PartnerB);
        await proxy.GetKpisAsync(null);

        _h.Cache.Invalidate(PartnerA);
        await proxy.GetKpisAsync(PartnerA);
        await proxy.GetKpisAsync(PartnerB);
        await proxy.GetKpisAsync(null);

        Assert.Equal(2, inner.Kpis(PartnerA));
        Assert.Equal(1, inner.Kpis(PartnerB));
        Assert.Equal(2, inner.Kpis(null));
    }

    [Fact]
    public async Task A_rebuild_invalidates_everything()
    {
        var (inner, proxy) = Proxy();
        await proxy.GetKpisAsync(PartnerB);

        _h.Cache.InvalidateAll();
        await proxy.GetKpisAsync(PartnerB);

        Assert.Equal(2, inner.Kpis(PartnerB));
    }

    [Fact]
    public async Task Series_are_cached_per_query()
    {
        var (inner, proxy) = Proxy();
        var revenue = new SeriesQuery(PartnerA, SeriesMetric.Revenue);

        await proxy.GetSeriesAsync(revenue);
        await proxy.GetSeriesAsync(revenue);
        await proxy.GetSeriesAsync(revenue with { Metric = SeriesMetric.Occupancy });

        Assert.Equal(2, inner.SeriesCalls.Count);
    }

    [Fact]
    public async Task With_the_real_dashboard_a_projected_event_shows_up_at_once()
    {
        var vehicle = _h.AddVehicle();
        var proxy = _h.CachingProxy(_h.Dashboard);
        Assert.Equal(0, (await proxy.GetKpisAsync(PartnerA)).VehiclesInService);

        var e = new VehicleStatusChangedIntegrationEvent(vehicle.Id, PartnerA, "Available", "InService", "Revizie", _h.Clock.UtcNow);
        await _h.Projector.HandleAsync(e);
        var afterEvent = await proxy.GetKpisAsync(PartnerA);
        await _h.Projector.HandleAsync(e); // repeat: no invalidation → cache hit

        Assert.Equal(1, afterEvent.VehiclesInService);
        Assert.Same(afterEvent, await proxy.GetKpisAsync(PartnerA));
    }
}

public sealed class DashboardTests
{
    [Fact]
    public async Task Kpis_of_a_company()
    {
        var s = new ReportingScenario();
        var h = s.Harness;
        // Today (30 Nov): A1 rented all day, a confirmed booking of A2 in December; documents of A1 expiring, of A2 expired
        h.AddBooking(s.A1, h.Local(11, 29, 10), h.Local(12, 1, 10), "Active", total: 1000m);
        h.AddBooking(s.A2, h.Local(12, 10, 10), h.Local(12, 12, 10), "Confirmed", total: 1000m);
        h.Store.DocumentList.Add(DocumentFact.Create(s.A1.Id, PartnerA, "RCA", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 10)));
        h.Store.DocumentList.Add(DocumentFact.Create(s.A2.Id, PartnerA, "ITP", new DateOnly(2025, 11, 20), new DateOnly(2026, 11, 20)));
        h.Store.DocumentList.Add(DocumentFact.Create(s.A1.Id, PartnerA, "CASCO", new DateOnly(2026, 1, 1), new DateOnly(2027, 6, 1)));

        var kpis = await h.Dashboard.GetKpisAsync(PartnerA);

        Assert.Equal(3400m + 999m, kpis.RevenueThisMonth); // the week + 10 Nov
        Assert.Equal(1000m, kpis.RevenueLastMonth);
        Assert.Equal(339.9m, kpis.RevenueChangePercent);
        Assert.Equal(50m, kpis.OccupancyTodayPercent);     // A1 of A1 + A2
        Assert.Equal(2, kpis.VehiclesTotal);
        Assert.Equal(1, kpis.ActiveRentals);
        Assert.Equal(1, kpis.ConfirmedUpcoming);
        Assert.Equal(1, kpis.VehiclesInService);
        Assert.Equal(1, kpis.DocumentsExpiringSoon);
        Assert.Equal(1, kpis.DocumentsExpired);
        Assert.Equal(1, kpis.OpenDamageCases);
    }

    [Fact]
    public async Task Revenue_series_per_day()
    {
        var s = new ReportingScenario();

        var series = await s.Harness.Dashboard.GetSeriesAsync(new SeriesQuery(PartnerA, SeriesMetric.Revenue, Modules.Reporting.Domain.Calculations.Granularity.Day,
            new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 29)));

        Assert.Equal(7, series.Points.Count);
        Assert.Equal(3400m, series.Points.Sum(p => p.Value));
        Assert.Equal(200m, series.Points.Single(p => p.Label == "2026-11-24").Value);   // the cancellation penalty
        Assert.Equal(1350m, series.Points.Single(p => p.Label == "2026-11-27").Value);  // completed 1000 + no-show 100 + late damage 250
    }
}

/// <summary>The multi-tenant protection proxy in front of reports and dashboard.</summary>
public sealed class TenantReportingProxyTests
{
    private readonly IReportingApi _inner = Substitute.For<IReportingApi>();

    public TenantReportingProxyTests()
    {
        _inner.GetDashboardAsync(default).ReturnsForAnyArgs(c => Result.Success(new DashboardKpis(c.Arg<Guid?>(), "MDL", 0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, default)));
        _inner.GenerateReportAsync(default, default, default!).ReturnsForAnyArgs(Result.Success(new Modules.Reporting.Domain.Documents.ReportFile([], "application/json", "x")));
        _inner.RebuildProjectionsAsync().ReturnsForAnyArgs(Result.Success(new RebuildResult(0, 0, 0, 0, 0, 0, 0, 0, default)));
    }

    private TenantReportingApiProxy For(ICurrentUser user) => new(_inner, user);

    [Fact]
    public async Task Admin_sees_the_global_view_or_any_company()
    {
        var proxy = For(TestCurrentUser.Admin());

        Assert.Null((await proxy.GetDashboardAsync(null)).Value.PartnerId);
        Assert.Equal(PartnerB, (await proxy.GetDashboardAsync(PartnerB)).Value.PartnerId);
        Assert.True((await proxy.RebuildProjectionsAsync()).IsSuccess);
    }

    [Fact]
    public async Task Operator_is_limited_to_his_company()
    {
        var proxy = For(TestCurrentUser.Operator(PartnerA));

        Assert.Equal(PartnerA, (await proxy.GetDashboardAsync(null)).Value.PartnerId);    // forced to his company
        var other = await proxy.GetDashboardAsync(PartnerB);
        await proxy.GenerateReportAsync(Modules.Reporting.Domain.Documents.ReportKind.Revenue, Modules.Reporting.Domain.Documents.ReportFormat.Pdf, new());

        Assert.Equal(ErrorType.NotFound, other.Error.Type);                               // does not reveal the other company
        await _inner.Received(1).GenerateReportAsync(Arg.Any<Modules.Reporting.Domain.Documents.ReportKind>(), Arg.Any<Modules.Reporting.Domain.Documents.ReportFormat>(),
            Arg.Is<Modules.Reporting.Application.Reports.ReportParameters>(p => p.PartnerId == PartnerA), Arg.Any<CancellationToken>());
        Assert.Equal(ErrorType.Forbidden, (await proxy.RebuildProjectionsAsync()).Error.Type);
        Assert.Equal(ErrorType.Forbidden, (await proxy.RunWeeklyReportAsync(null)).Error.Type);
    }

    [Fact]
    public async Task Mechanics_and_clients_get_no_reports()
    {
        Assert.Equal(ErrorType.Forbidden, (await For(TestCurrentUser.Mechanic(PartnerA)).GetDashboardAsync(PartnerA)).Error.Type);
        Assert.Equal(ErrorType.Forbidden, (await For(TestCurrentUser.Client()).GetDashboardAsync(null)).Error.Type);
    }
}

public sealed class WeeklyReportTests
{
    private readonly ReportingScenario _s = new();
    private static readonly Guid OperatorId = Guid.NewGuid();
    private static readonly Guid AdminId = Guid.NewGuid();

    public WeeklyReportTests()
    {
        var contacts = _s.Harness.Contacts;
        contacts.ListStaffAsync(PartnerA, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new UserContact(OperatorId, "Operator A", "op@a.md", null, "ro", Roles.Operator, PartnerA, true)]);
        contacts.ListStaffAsync(PartnerB, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);
        contacts.ListStaffAsync(null, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new UserContact(AdminId, "Admin", "admin@rentcar.local", null, "ro", Roles.Admin, null, true)]);
    }

    [Fact]
    public async Task Monday_morning_last_weeks_report_goes_by_email_with_the_pdf_once()
    {
        var sent = new List<NotificationMessage>();
        _s.Harness.Notifications.SendAsync(Arg.Do<NotificationMessage>(sent.Add), Arg.Any<CancellationToken>()).Returns(Result.Success());

        var first = await _s.Harness.Weekly.RunIfDueAsync();   // Monday 30 Nov, 10:00
        var second = await _s.Harness.Weekly.RunIfDueAsync();

        Assert.Equal(new DateOnly(2026, 11, 23), first!.WeekStart);
        Assert.Equal((2, 2, false), (first.Reports, first.Recipients, first.AlreadySent));
        Assert.True(second!.AlreadySent);
        Assert.Equal(2, sent.Count);

        var toOperator = sent.Single(m => m.RecipientUserId == OperatorId);
        Assert.Equal(NotificationChannel.Email, toOperator.Channel);
        Assert.Equal(NotificationTopics.WeeklyReport, toOperator.Topic);
        Assert.Contains("Firma A", toOperator.Subject);
        Assert.Contains("Venit net: 3,400", toOperator.Body);
        var pdf = Assert.Single(toOperator.Attachments!);
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Content, 0, 4));
        Assert.Contains("toate firmele", sent.Single(m => m.RecipientUserId == AdminId).Subject);
        Assert.Single(_s.Harness.Store.RunList);
    }

    [Fact]
    public async Task A_manual_run_for_one_company_reaches_only_its_operators_and_does_not_replace_the_scheduled_send()
    {
        var manual = await _s.Harness.Weekly.RunAsync(new DateOnly(2026, 11, 23), manual: true, PartnerA);

        Assert.Equal((1, 1), (manual.Value.Reports, manual.Value.Recipients));
        await _s.Harness.Notifications.Received(1).SendAsync(Arg.Is<NotificationMessage>(m => m.RecipientUserId == OperatorId), Arg.Any<CancellationToken>());
        Assert.Empty(_s.Harness.Store.RunList);                       // not recorded …
        Assert.False((await _s.Harness.Weekly.RunIfDueAsync())!.AlreadySent); // … so Monday's job still sends
    }

    [Fact]
    public async Task Not_before_the_configured_hour()
    {
        _s.Harness.Time.Now = new DateTimeOffset(_s.Harness.Local(11, 30, 6)); // Monday 06:00 local

        Assert.Null(await _s.Harness.Weekly.RunIfDueAsync());
        await _s.Harness.Notifications.DidNotReceiveWithAnyArgs().SendAsync(default!);
    }

    [Fact]
    public async Task A_missed_monday_is_caught_up_later_in_the_week()
    {
        _s.Harness.Time.Now = new DateTimeOffset(_s.Harness.Local(12, 2, 9)); // Wednesday

        var result = await _s.Harness.Weekly.RunIfDueAsync();

        Assert.Equal(new DateOnly(2026, 11, 23), result!.WeekStart);
        Assert.False(result.AlreadySent);
    }
}
