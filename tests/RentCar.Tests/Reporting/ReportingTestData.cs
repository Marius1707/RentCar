using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Reporting.Application;
using RentCar.Modules.Reporting.Application.Dashboard;
using RentCar.Modules.Reporting.Application.Projections;
using RentCar.Modules.Reporting.Application.Reports;
using RentCar.Modules.Reporting.Domain.ReadModel;
using RentCar.Modules.Reporting.Infrastructure.Export;
using RentCar.Shared.Results;

namespace RentCar.Tests.Reporting;

/// <summary>The read model in lists; the same IQueryable compositions as EF Core run on them.</summary>
internal sealed class InMemoryReportingStore : IReportingStore
{
    public List<BookingFact> BookingList { get; } = [];
    public List<VehicleFact> VehicleList { get; } = [];
    public List<VehicleStatusChange> StatusChangeList { get; } = [];
    public List<CashMovement> CashList { get; } = [];
    public List<InvoiceFact> InvoiceList { get; } = [];
    public List<DamageFact> DamageList { get; } = [];
    public List<WorkOrderFact> WorkOrderList { get; } = [];
    public List<DocumentFact> DocumentList { get; } = [];
    public List<ScheduledReportRun> RunList { get; } = [];
    public int Saves { get; private set; }

    public IQueryable<BookingFact> Bookings => BookingList.AsQueryable();
    public IQueryable<VehicleFact> Vehicles => VehicleList.AsQueryable();
    public IQueryable<VehicleStatusChange> StatusChanges => StatusChangeList.AsQueryable();
    public IQueryable<CashMovement> CashMovements => CashList.AsQueryable();
    public IQueryable<InvoiceFact> Invoices => InvoiceList.AsQueryable();
    public IQueryable<DamageFact> Damages => DamageList.AsQueryable();
    public IQueryable<WorkOrderFact> WorkOrders => WorkOrderList.AsQueryable();
    public IQueryable<DocumentFact> Documents => DocumentList.AsQueryable();
    public IQueryable<ScheduledReportRun> Runs => RunList.AsQueryable();

    public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default) => Task.FromResult(query.ToList());

    public void Add<T>(T entity) where T : class
    {
        switch (entity)
        {
            case BookingFact b: BookingList.Add(b); break;
            case VehicleFact v: VehicleList.Add(v); break;
            case VehicleStatusChange c: StatusChangeList.Add(c); break;
            case CashMovement m: CashList.Add(m); break;
            case InvoiceFact i: InvoiceList.Add(i); break;
            case DamageFact d: DamageList.Add(d); break;
            case WorkOrderFact w: WorkOrderList.Add(w); break;
            case DocumentFact doc: DocumentList.Add(doc); break;
            case ScheduledReportRun r: RunList.Add(r); break;
            default: throw new ArgumentException($"Unknown entity {typeof(T).Name}");
        }
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        Saves++;
        return Task.CompletedTask;
    }

    public Task ReplaceAllAsync(ReadModelSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        Replace(BookingList, snapshot.Bookings);
        Replace(VehicleList, snapshot.Vehicles);
        Replace(CashList, snapshot.CashMovements);
        Replace(InvoiceList, snapshot.Invoices);
        Replace(DamageList, snapshot.Damages);
        Replace(WorkOrderList, snapshot.WorkOrders);
        Replace(DocumentList, snapshot.Documents);
        Saves++;
        return Task.CompletedTask;
    }

    private static void Replace<T>(List<T> list, IEnumerable<T> items)
    {
        list.Clear();
        list.AddRange(items);
    }
}

/// <summary>Reporting wired with the in-memory store, the real reports / exporters / projector, and substitutes for the other modules.</summary>
internal sealed class ReportingHarness
{
    /// <summary>Monday 30.11.2026, 10:00 in Chisinau (UTC+2).</summary>
    public static readonly DateTime Now = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

    public static readonly Guid PartnerA = Guid.Parse("0193a1b2-0000-7000-8000-00000000a001");
    public static readonly Guid PartnerB = Guid.Parse("0193a1b2-0000-7000-8000-00000000b001");
    public static readonly Guid LocationA = Guid.Parse("0193a1b2-0000-7000-8000-00000000a0c1");
    public static readonly Guid LocationB = Guid.Parse("0193a1b2-0000-7000-8000-00000000b0c1");
    public static readonly Guid CustomerId = Guid.Parse("0193a1b2-0000-7000-8000-0000000c0001");

    public ReportingHarness()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        Time = new TestTimeProvider(Now);
        Clock = TestClocks.Chisinau(Time);
        Partners.GetPartnerAsync(default).ReturnsForAnyArgs(c => new PartnerInfo(c.Arg<Guid>(), c.Arg<Guid>() == PartnerA ? "Firma A" : "Firma B", "100", "a@b.md", "+373", true));
        Partners.GetLocationAsync(default).ReturnsForAnyArgs(c => new LocationInfo(c.Arg<Guid>(), PartnerA, c.Arg<Guid>() == LocationA ? "Centru" : "Aeroport", "Str. 1", "Chișinău", "MD", null));
        Customers.GetCustomerAsync(default).ReturnsForAnyArgs(c => new CustomerInfo(c.Arg<Guid>(), "client@example.md", "Ion Popescu", null, null, "B", CustomerVerificationStatus.Approved, false, null));
        Notifications.SendAsync(default!).ReturnsForAnyArgs(Result.Success());

        var options = Options.Create(Options_);
        Context = new ReportContext(Store, Clock, new ReportLabels(Partners, Customers), options, new ReportParametersValidator(options));
        Exporters = [new JsonReportExporter(), new PdfReportExporter(), new ExcelReportExporter(), new CsvReportExporter()];
        Factory = new ReportFactory(Exporters, Context);
        Projector = new ReportingProjector(Store, Cache, Fleet, NullLogger<ReportingProjector>.Instance);
        Dashboard = new DashboardService(Store, Clock, options);
        Weekly = new WeeklyReportService(Factory, Store, Contacts, Partners, Notifications, Clock, options, NullLogger<WeeklyReportService>.Instance);
    }

    public ReportingOptions Options_ { get; } = new();
    public InMemoryReportingStore Store { get; } = new();
    public ReportCacheGenerations Cache { get; } = new();
    public IPartnerDirectory Partners { get; } = Substitute.For<IPartnerDirectory>();
    public ICustomerDirectory Customers { get; } = Substitute.For<ICustomerDirectory>();
    public IFleetDirectory Fleet { get; } = Substitute.For<IFleetDirectory>();
    public IUserContactDirectory Contacts { get; } = Substitute.For<IUserContactDirectory>();
    public INotificationSender Notifications { get; } = Substitute.For<INotificationSender>();
    public TestTimeProvider Time { get; }
    public Shared.Time.IClock Clock { get; }
    public ReportContext Context { get; }
    public IReadOnlyList<IReportExporter> Exporters { get; }
    public ReportFactory Factory { get; }
    public ReportingProjector Projector { get; }
    public DashboardService Dashboard { get; }
    public WeeklyReportService Weekly { get; }

    public CachingReportProxy CachingProxy(IDashboardService inner, IMemoryCache? cache = null) =>
        new(inner, cache ?? new MemoryCache(new MemoryCacheOptions()), Cache, Microsoft.Extensions.Options.Options.Create(Options_), NullLogger<CachingReportProxy>.Instance);

    /// <summary>UTC instant of a local (Chisinau) date and hour.</summary>
    public DateTime Local(int month, int day, int hour = 0, int year = 2026) => Clock.ToUtc(new DateTime(year, month, day, hour, 0, 0));

    // ---- Read-model builders (through the same snapshot path as a rebuild) ----

    public VehicleFact AddVehicle(Guid? id = null, Guid? partnerId = null, VehicleClass vehicleClass = VehicleClass.Economy, Guid? locationId = null,
        DateTime? registeredAt = null, string status = "Available", string registration = "ABC 001")
    {
        var vehicle = VehicleFact.FromSnapshot(new VehicleSnapshot(id ?? Guid.CreateVersion7(), partnerId ?? PartnerA, locationId ?? LocationA, vehicleClass,
            registration, "Skoda", "Fabia", status, registeredAt ?? Local(1, 1), null));
        Store.VehicleList.Add(vehicle);
        return vehicle;
    }

    public BookingFact AddBooking(VehicleFact vehicle, DateTime pickupAt, DateTime returnAt, string status, decimal total = 0m, decimal paid = 0m, decimal refunded = 0m,
        DateTime? closedAt = null, IReadOnlyList<BookingLine>? lines = null, IReadOnlyList<BookingLine>? charges = null, IReadOnlyList<RentalExtraSelection>? extras = null,
        Guid? customerId = null, Guid? locationId = null, DateTime? createdAt = null)
    {
        var booking = BookingFact.FromSnapshot(new BookingSnapshot(
            Guid.CreateVersion7(), vehicle.PartnerId, customerId ?? CustomerId, vehicle.Id, vehicle.Class, locationId ?? vehicle.LocationId, locationId ?? vehicle.LocationId,
            pickupAt, returnAt, status, createdAt ?? pickupAt.AddDays(-3), closedAt ?? returnAt, null, null, closedAt, "MDL", total, paid, refunded,
            lines ?? [new BookingLine("Base", "Bază", total)], charges ?? [], extras ?? []));
        Store.BookingList.Add(booking);
        return booking;
    }
}
