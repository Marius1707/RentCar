using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Maintenance.Application;
using RentCar.Modules.Maintenance.Application.Mediation;
using RentCar.Modules.Maintenance.Application.Processes;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Results;

namespace RentCar.Tests.Maintenance;

internal sealed class InMemoryMaintenanceRepository : IMaintenanceRepository
{
    public List<WorkOrder> WorkOrders { get; } = [];
    public List<MaintenancePlan> Plans { get; } = [];
    public List<ServiceRecord> Records { get; } = [];
    public List<Workshop> Workshops { get; } = [];
    public List<ServiceHold> Holds { get; } = [];
    public List<MaintenanceAlert> Alerts { get; } = [];
    public int Saves { get; private set; }

    public Task<WorkOrder?> GetWorkOrderAsync(Guid id, CancellationToken ct = default) => Task.FromResult(WorkOrders.FirstOrDefault(o => o.Id == id));

    public Task<WorkOrder?> GetWorkOrderForDamageCaseAsync(Guid damageCaseId, CancellationToken ct = default) => Task.FromResult(WorkOrders.FirstOrDefault(o => o.DamageCaseId == damageCaseId));

    public Task<IReadOnlyList<WorkOrder>> ListWorkOrdersAsync(WorkOrderFilter filter, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<WorkOrder>>(WorkOrders.Where(o => filter.PartnerId is null || o.PartnerId == filter.PartnerId).ToList());

    public Task<IReadOnlyList<WorkOrder>> ListClosedWorkOrdersAsync(Guid vehicleId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<WorkOrder>>(WorkOrders.Where(o => o.VehicleId == vehicleId && o.Status == WorkOrderStatus.Closed && o.ClosedAt >= fromUtc && o.ClosedAt < toUtc).ToList());

    public void Add(WorkOrder workOrder) => WorkOrders.Add(workOrder);

    public Task<MaintenancePlan?> GetPlanAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Plans.FirstOrDefault(p => p.Id == id));

    public Task<IReadOnlyList<MaintenancePlan>> ListPlansAsync(Guid? partnerId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaintenancePlan>>(Plans.Where(p => partnerId is null || p.PartnerId == partnerId).ToList());

    public void Add(MaintenancePlan plan) => Plans.Add(plan);

    public Task<IReadOnlyList<ServiceRecord>> ListServiceRecordsAsync(Guid vehicleId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ServiceRecord>>(Records.Where(r => r.VehicleId == vehicleId).ToList());

    public void Add(ServiceRecord record) => Records.Add(record);

    public Task<Workshop?> GetWorkshopAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Workshops.FirstOrDefault(w => w.Id == id));

    public Task<IReadOnlyList<Workshop>> ListWorkshopsAsync(Guid? partnerId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Workshop>>(Workshops.Where(w => partnerId is null || w.PartnerId == partnerId).ToList());

    public void Add(Workshop workshop) => Workshops.Add(workshop);

    public Task<IReadOnlyList<ServiceHold>> ListOpenHoldsAsync(Guid? vehicleId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ServiceHold>>(Holds.Where(h => h.IsOpen && (vehicleId is null || h.VehicleId == vehicleId)).ToList());

    public void Add(ServiceHold hold) => Holds.Add(hold);

    public Task<bool> AlertSentAsync(AlertKind kind, Guid vehicleId, string key, string level, CancellationToken ct = default) =>
        Task.FromResult(Alerts.Any(a => a.Kind == kind && a.VehicleId == vehicleId && a.Key == key && a.Level == level));

    public void Add(MaintenanceAlert alert) => Alerts.Add(alert);

    public Task<Result> SaveChangesAsync(CancellationToken ct = default)
    {
        Saves++;
        return Task.FromResult(Result.Success());
    }
}

/// <summary>Maintenance services wired with the in-memory repository, the real mediator / processes and substitutes for the other modules.</summary>
internal sealed class MaintenanceHarness
{
    public static readonly DateTime Now = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc); // 10:00 in Chisinau
    public static readonly Guid PartnerId = Guid.Parse("0193a1b2-0000-7000-8000-0000000003aa");
    public static readonly Guid VehicleId = Guid.Parse("0193a1b2-0000-7000-8000-0000000003bb");
    public static readonly Guid MechanicId = Guid.Parse("0193a1b2-0000-7000-8000-0000000003cc");

    public MaintenanceHarness(int mileage = 28_500, string status = "Available")
    {
        Time = new TestTimeProvider(Now);
        Clock = TestClocks.Chisinau(Time);
        CurrentUser = new TestCurrentUser(Shared.Auth.UserRole.Mechanic, PartnerId, MechanicId);
        VehicleIs(mileage, status);
        Reassigner.ReassignAffectedBookingsAsync(default, default, default, default!).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<BookingReassignmentResult>>([]));
        Notifications.SendAsync(default!).ReturnsForAnyArgs(Result.Success());
        Customers.GetCustomerAsync(default).ReturnsForAnyArgs(c => new CustomerInfo(c.Arg<Guid>(), "client@example.md", "Ion Popescu", null, null, "B", CustomerVerificationStatus.Approved, false, null));
        Inspections.StartAsync(default, default!).ReturnsForAnyArgs(Result.Success(QualityInspectionId));

        var options = Options.Create(Options_);
        Mediator = new MaintenanceMediator(
            new FleetAvailabilityColleague(Repository, Clock),
            new BookingsColleague(Reassigner),
            new ClientNotificationColleague(Customers, Notifications, Clock, NullLogger<ClientNotificationColleague>.Instance),
            NullLogger<MaintenanceMediator>.Instance);
        Plans = new PlanService(Repository, Fleet, Clock, options);
        var services = new WorkOrderProcessServices(Repository, Mediator, Inspections, Fleet, Clock, options);
        Processes = new WorkOrderProcessProvider([
            new ScheduledServiceWorkOrder(services, Plans), new RepairWorkOrder(services), new TireChangeWorkOrder(services, Plans), new DamageRepairWorkOrder(services)]);
        WorkOrders = new WorkOrderService(Repository, Processes, Mediator, Plans, Fleet, CurrentUser, Clock, options);
        Alerts = new AlertService(Repository, Plans, Mediator, Fleet, Clock, options, NullLogger<AlertService>.Instance);
        Costs = new CostService(Repository, Bookings, Revenue, Clock, options);
    }

    public static readonly Guid QualityInspectionId = Guid.Parse("0193a1b2-0000-7000-8000-0000000003dd");

    public MaintenanceOptions Options_ { get; } = new();
    public InMemoryMaintenanceRepository Repository { get; } = new();
    public IFleetDirectory Fleet { get; } = Substitute.For<IFleetDirectory>();
    public IVehicleBookingsReassigner Reassigner { get; } = Substitute.For<IVehicleBookingsReassigner>();
    public INotificationSender Notifications { get; } = Substitute.For<INotificationSender>();
    public ICustomerDirectory Customers { get; } = Substitute.For<ICustomerDirectory>();
    public IMaintenanceInspectionService Inspections { get; } = Substitute.For<IMaintenanceInspectionService>();
    public IPartnerDirectory Partners { get; } = Substitute.For<IPartnerDirectory>();
    public IStaffDirectory Staff { get; } = Substitute.For<IStaffDirectory>();
    public IBookingDirectory Bookings { get; } = Substitute.For<IBookingDirectory>();
    public IRevenueDirectory Revenue { get; } = Substitute.For<IRevenueDirectory>();
    public TestTimeProvider Time { get; }
    public Shared.Time.IClock Clock { get; }
    public TestCurrentUser CurrentUser { get; }
    public MaintenanceMediator Mediator { get; }
    public PlanService Plans { get; }
    public WorkOrderProcessProvider Processes { get; }
    public WorkOrderService WorkOrders { get; }
    public AlertService Alerts { get; }
    public CostService Costs { get; }

    public static FleetVehicleInfo Vehicle(int mileage = 28_500, string status = "Available", Guid? id = null) =>
        new(id ?? VehicleId, PartnerId, Guid.NewGuid(), "ABC 123", "Skoda", "Octavia", VehicleClass.Compact, 5, status == "Available", FuelType.Diesel,
            Transmission.Manual, [], status is not ("InService" or "Damaged"), mileage, status);

    public void VehicleIs(int mileage, string status = "Available")
    {
        Fleet.GetVehicleAsync(VehicleId, Arg.Any<CancellationToken>()).Returns(Vehicle(mileage, status));
        Fleet.ListAllVehiclesAsync(Arg.Any<CancellationToken>()).Returns([Vehicle(mileage, status)]);
    }

    /// <summary>Plan of the whole fleet: oil every 15 000 km or 12 months (with 2 standard parts), tyres every 6 months.</summary>
    public MaintenancePlan FleetPlan(DateOnly? startsOn = null)
    {
        var plan = TestOk(MaintenancePlan.Create(PartnerId, "Plan flotă", null, null, null, null,
        [
            new PlanTask("OIL", "Schimb ulei și filtre", WorkOrderKind.ScheduledService, 15_000, 12, 1.5m,
                [new StandardPart("Ulei 5W30", "5W30-5L", 5, 120m), new StandardPart("Filtru ulei", "OF-123", 1, 150m)]),
            new PlanTask("TYRES", "Anvelope sezoniere", WorkOrderKind.TireChange, null, 6, 1m, [])
        ], startsOn ?? new DateOnly(2026, 1, 15)));
        Repository.Add(plan);
        return plan;
    }

    public static T TestOk<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null);
        return result.Value;
    }

    public static void TestOk(Result result) => Assert.True(result.IsSuccess, result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null);

    public static BookingReassignmentResult Moved(Guid bookingId) =>
        new(bookingId, Guid.NewGuid(), Now.AddDays(1), Now.AddDays(3), Guid.NewGuid(), "VW Golf (XYZ 789)", null, []);

    public static BookingReassignmentResult NotMoved(Guid bookingId, Guid customerId, bool active = false) =>
        new(bookingId, customerId, Now.AddDays(1), Now.AddDays(3), null, null, "No other free Compact vehicle", ["Dacia Logan (DEF 456), clasa Economy"], active);
}
