using FluentValidation;
using NSubstitute;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Bookings.Domain;
using RentCar.Modules.Fleet.Application.Vehicles;
using RentCar.Modules.Fleet.Domain.Vehicles;
using FleetVehicle = RentCar.Modules.Fleet.Domain.Vehicles.Vehicle;
using RentCar.Modules.Reporting.Application;
using RentCar.Shared.Auth;
using RentCar.Shared.Files;
using RentCar.Shared.Results;
using static RentCar.Tests.Booking.BookingTestHarness;

namespace RentCar.Tests.Booking;

/// <summary>Backend additions for the operator's interface (frontend step 2).</summary>
public sealed class OperatorPortalBackendTests
{
    private readonly BookingTestHarness _h = new();

    private OperatorBookingService Service() => new(
        _h.Repository, _h.Invoker, _h.Factory, Substitute.For<IRentalFacade>(), Substitute.For<IPartnerDirectory>(), _h.Customers, _h.Fleet, _h.Policies, _h.Clock,
        new ReasonRequestValidator(), new ExtendBookingRequestValidator(), new StartRentalRequestValidator(), new FinishRentalRequestValidator(), new BookingPolicyRequestValidator());

    private static FleetVehicleInfo Car(Guid id, string plate, string make = "Skoda", string model = "Octavia") =>
        new(id, PartnerId, LocationId, plate, make, model, VehicleClass.Compact, 5, true);

    // ---- booking table: free text, windows, late returns, names ----

    [Fact]
    public async Task The_text_search_finds_bookings_by_plate_client_or_booking_id_and_rows_carry_names()
    {
        var skoda = Guid.NewGuid();
        var dacia = Guid.NewGuid();
        var bySkoda = _h.Store(_h.BookingIn(BookingStatus.Confirmed, skoda));
        var byDacia = _h.Store(_h.BookingIn(BookingStatus.Confirmed, dacia, Now.AddDays(10)));
        _h.Fleet.GetVehiclesByPartnerAsync(PartnerId, Arg.Any<CancellationToken>()).Returns([Car(skoda, "CAB123"), Car(dacia, "XYZ999", "Dacia", "Logan")]);
        _h.Fleet.GetVehicleAsync(skoda, Arg.Any<CancellationToken>()).Returns(Car(skoda, "CAB123"));
        _h.Fleet.GetVehicleAsync(dacia, Arg.Any<CancellationToken>()).Returns(Car(dacia, "XYZ999", "Dacia", "Logan"));
        _h.Customers.SearchCustomerIdsAsync("Popescu", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([CustomerId]);
        _h.Customers.SearchCustomerIdsAsync(Arg.Is<string>(t => t != "Popescu"), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([]);

        var byPlate = await Service().ListAsync(new OperatorBookingQuery { PartnerId = PartnerId, Text = "cab 123" });
        Assert.Equal([bySkoda.Id], byPlate.Value.Items.Select(i => i.Id));
        var row = byPlate.Value.Items[0];
        Assert.Equal("Skoda Octavia", row.VehicleName);
        Assert.Equal("CAB123", row.RegistrationNumber);
        Assert.Equal("Ion Popescu", row.CustomerName);
        Assert.Equal(bySkoda.NetPaid, row.PaidAmount);

        var byModel = await Service().ListAsync(new OperatorBookingQuery { PartnerId = PartnerId, Text = "logan" });
        Assert.Equal([byDacia.Id], byModel.Value.Items.Select(i => i.Id));

        var byClient = await Service().ListAsync(new OperatorBookingQuery { PartnerId = PartnerId, Text = "Popescu" });
        Assert.Equal(2, byClient.Value.TotalCount);

        var byId = await Service().ListAsync(new OperatorBookingQuery { PartnerId = PartnerId, Text = byDacia.Id.ToString()[^8..].ToUpperInvariant() });
        Assert.Equal([byDacia.Id], byId.Value.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Pickup_and_return_windows_late_returns_and_the_client_filter_select_the_right_bookings()
    {
        var tomorrow = _h.Store(_h.BookingIn(BookingStatus.Confirmed, pickupAt: Now.AddDays(1)));
        var nextWeek = _h.Store(_h.BookingIn(BookingStatus.Confirmed, pickupAt: Now.AddDays(7)));
        var late = _h.Store(_h.BookingIn(BookingStatus.Active, pickupAt: Now.AddDays(-5), days: 3)); // due back 2 days ago
        _h.Fleet.GetVehicleAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((FleetVehicleInfo?)null);

        var pickups = await Service().ListAsync(new OperatorBookingQuery { PickupFrom = Now.AddHours(12), PickupTo = Now.AddDays(2) });
        Assert.Equal([tomorrow.Id], pickups.Value.Items.Select(i => i.Id));

        var returns = await Service().ListAsync(new OperatorBookingQuery { ReturnFrom = Now.AddDays(9), ReturnTo = Now.AddDays(11) });
        Assert.Equal([nextWeek.Id], returns.Value.Items.Select(i => i.Id));

        var overdue = await Service().ListAsync(new OperatorBookingQuery { OverdueReturn = true });
        Assert.Equal([late.Id], overdue.Value.Items.Select(i => i.Id));
        Assert.Null(overdue.Value.Items[0].VehicleName); // vehicle unknown to Fleet: the row is still listed

        var client = await Service().ListAsync(new OperatorBookingQuery { CustomerId = Guid.NewGuid() });
        Assert.Equal(0, client.Value.TotalCount);
    }

    [Fact]
    public async Task The_proxy_lists_only_the_operators_company()
    {
        var inner = Substitute.For<IBookingOperatorService>();
        inner.ListAsync(default!).ReturnsForAnyArgs(Result.Success(new PagedResult<OperatorBookingListItemDto>([], 1, 20, 0)));
        var proxy = new TenantBookingOperatorServiceProxy(inner, new TestCurrentUser(UserRole.Operator, PartnerId, OperatorId));

        await proxy.ListAsync(new OperatorBookingQuery { PartnerId = Guid.NewGuid(), Text = "x" });

        await inner.Received(1).ListAsync(Arg.Is<OperatorBookingQuery>(q => q.PartnerId == PartnerId && q.Text == "x"), Arg.Any<CancellationToken>());
    }

    // ---- return preview ----

    [Fact]
    public async Task The_return_preview_shows_every_fee_and_the_deposit_split_without_changing_the_booking()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active)); // pickup 1000 km, 100 % fuel, 3 days, deposit 1000
        _h.Clock.Now = booking.ReturnAt.AddHours(3); // 3 h late

        // 2000 km (900 included → 100 km × 2), 80 % fuel (20 % × 15), dirty (250), 3 h × 100, approved damage 400
        var preview = await Service().PreviewReturnAsync(booking.Id, new ReturnPreviewRequest(2000, 80, IsClean: false, TrafficFines: 0, ApprovedDamages: 400));

        Assert.True(preview.IsSuccess, preview.IsFailure ? preview.Error.Message : null);
        var p = preview.Value;
        Assert.Equal(200m, p.Charges.Single(c => c.Kind == BookingChargeKind.ExtraKm).Amount);
        Assert.Equal(300m, p.Charges.Single(c => c.Kind == BookingChargeKind.Fuel).Amount);
        Assert.Equal(300m, p.Charges.Single(c => c.Kind == BookingChargeKind.LateReturn).Amount);
        Assert.Equal(250m, p.Charges.Single(c => c.Kind == BookingChargeKind.Cleaning).Amount);
        Assert.Equal(400m, p.Charges.Single(c => c.Kind == BookingChargeKind.Damage).Amount);
        Assert.Equal(1450m, p.TotalFees);
        Assert.Equal(1000m, p.FromDeposit);
        Assert.Equal(450m, p.ToCharge);
        Assert.Equal(0m, p.DepositReleased);
        Assert.Equal(1000, p.DrivenKm);
        Assert.Equal(900, p.IncludedKm);
        Assert.Equal(3, p.HoursLate);

        Assert.Equal(BookingStatus.Active, booking.Status);
        Assert.Empty(booking.Charges);
        await _h.Payments.DidNotReceiveWithAnyArgs().CaptureDepositAsync(default, default, default!);
    }

    [Fact]
    public async Task A_clean_on_time_return_releases_the_whole_deposit_and_only_active_rentals_can_be_previewed()
    {
        var booking = _h.Store(_h.BookingIn(BookingStatus.Active));
        _h.Clock.Now = booking.ReturnAt.AddMinutes(-30);

        var clean = await Service().PreviewReturnAsync(booking.Id, new ReturnPreviewRequest(1500, 100, true, 0));
        Assert.Empty(clean.Value.Charges);
        Assert.Equal(1000m, clean.Value.DepositReleased);

        var confirmed = _h.Store(_h.BookingIn(BookingStatus.Confirmed));
        Assert.True((await Service().PreviewReturnAsync(confirmed.Id, new ReturnPreviewRequest(1500, 100, true, 0))).IsFailure);
        Assert.Equal(ErrorType.Validation, (await Service().PreviewReturnAsync(booking.Id, new ReturnPreviewRequest(1500, 120, true, 0))).Error.Type);
    }
}

public sealed class FleetOperatorTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Partner = Guid.NewGuid();

    private static FleetVehicle Car(string plate)
    {
        var v = FleetVehicle.Register(Partner, Guid.NewGuid(), $"WVWZZZ1KZ8W{Random.Shared.Next(100000, 999999)}", plate, "Skoda", "Octavia", 2023, 10_000,
            FuelType.Diesel, Transmission.Manual, 5, VehicleClass.Compact, "Alb", null, null, Now);
        v.ClearDomainEvents();
        return v;
    }

    private static (VehicleService Service, IVehicleRepository Repository, IFileStorage Files) Service(params FleetVehicle[] vehicles)
    {
        var repository = Substitute.For<IVehicleRepository>();
        repository.ListWithDocumentsAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(vehicles);
        foreach (var v in vehicles) repository.GetByIdAsync(v.Id, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(v);
        repository.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(Result.Success());
        var files = Substitute.For<IFileStorage>();
        files.SaveAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(c => new StoredFile($"{c.ArgAt<string>(0)}/{c.ArgAt<string>(1)}", c.ArgAt<string>(2), 4, "x"));
        var time = new TestTimeProvider(new DateTimeOffset(Now));
        var service = new VehicleService(repository, time, TestClocks.Chisinau(time),
            Substitute.For<IValidator<RegisterVehicleRequest>>(), Substitute.For<IValidator<UpdateVehicleRequest>>(), Substitute.For<IValidator<ChangeVehicleStatusRequest>>(),
            Substitute.For<IValidator<AddVehicleDocumentRequest>>(), Substitute.For<IValidator<VehicleSearchQuery>>(), Substitute.For<IPartnerDirectory>(), files);
        return (service, repository, files);
    }

    [Fact]
    public async Task Expiring_documents_are_the_latest_of_each_type_within_the_window_with_days_left()
    {
        var car = Car("ABC 123");
        var today = new DateOnly(2026, 12, 1);
        car.AddDocument(VehicleDocumentType.Rca, "RCA-old", today.AddYears(-1), today.AddDays(5), Now);
        car.AddDocument(VehicleDocumentType.Rca, "RCA-new", today, today.AddYears(1), Now); // renewal: the old one no longer counts
        car.AddDocument(VehicleDocumentType.Itp, "ITP-1", today.AddYears(-1), today.AddDays(-2), Now); // expired
        car.AddDocument(VehicleDocumentType.Casco, "CASCO-1", today.AddYears(-1), today.AddDays(20), Now);

        var result = await Service(car).Service.ListExpiringDocumentsAsync(Partner, 30);

        Assert.Equal(["ITP-1", "CASCO-1"], result.Value.Select(d => d.Number));
        var itp = result.Value[0];
        Assert.True(itp.IsExpired);
        Assert.True(itp.IsMandatory);
        Assert.Equal(-2, itp.DaysLeft);
        Assert.Equal(20, result.Value[1].DaysLeft);
        Assert.False(result.Value[1].IsMandatory);
    }

    [Fact]
    public async Task A_photo_is_stored_added_as_a_public_url_and_removed_with_its_file()
    {
        var car = Car("ABC 123");
        var (service, _, files) = Service(car);
        var jpeg = Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);

        var added = await service.AddPhotoAsync(car.Id, new VehiclePhotoRequest($"data:image/jpeg;base64,{jpeg}"));

        Assert.True(added.IsSuccess, added.IsFailure ? added.Error.Message : null);
        var url = Assert.Single(added.Value.Photos);
        Assert.StartsWith($"/api/catalog/vehicles/{car.Id}/photos/", url);
        Assert.EndsWith(".jpg", url);
        await files.Received(1).SaveAsync($"vehicle-photos/{car.Id:N}", Arg.Any<string>(), "image/jpeg", Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());

        var fileName = url.Split('/')[^1];
        var removed = await service.RemovePhotoAsync(car.Id, fileName);
        Assert.Empty(removed.Value.Photos);
        await files.Received(1).DeleteAsync($"vehicle-photos/{car.Id:N}/{fileName}", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Photos_that_are_not_jpeg_or_png_and_more_than_the_limit_are_refused()
    {
        var car = Car("ABC 123");
        var (service, _, _) = Service(car);
        Assert.Equal("Fleet.InvalidPhoto", (await service.AddPhotoAsync(car.Id, new VehiclePhotoRequest(Convert.ToBase64String("GIF89a"u8.ToArray())))).Error.Code);

        for (var i = 0; i < VehicleService.MaxPhotos; i++) Assert.True(car.AddPhoto($"/x/{i}.jpg", VehicleService.MaxPhotos, Now).IsSuccess);
        var png = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 1]);
        Assert.Equal("Fleet.TooManyPhotos", (await service.AddPhotoAsync(car.Id, new VehiclePhotoRequest(png))).Error.Code);
        Assert.Equal(ErrorType.NotFound, (await service.RemovePhotoAsync(car.Id, "missing.jpg")).Error.Type);
    }

    [Fact]
    public async Task The_fleet_proxy_lists_expiring_documents_only_for_the_own_company()
    {
        var inner = Substitute.For<IVehicleService>();
        inner.ListExpiringDocumentsAsync(default, default).ReturnsForAnyArgs(Result.Success<IReadOnlyList<ExpiringDocumentDto>>([]));
        var own = Guid.NewGuid();

        await new TenantVehicleServiceProxy(inner, new TestCurrentUser(UserRole.Operator, own)).ListExpiringDocumentsAsync(Guid.NewGuid(), 30);
        await inner.Received(1).ListExpiringDocumentsAsync(own, 30, Arg.Any<CancellationToken>());

        var client = await new TenantVehicleServiceProxy(inner, TestCurrentUser.Client()).ListExpiringDocumentsAsync(null, 30);
        Assert.Equal(ErrorType.Forbidden, client.Error.Type);
    }

    [Fact]
    public async Task The_reporting_proxy_scopes_the_status_history_to_the_operators_company()
    {
        var inner = Substitute.For<IReportingApi>();
        inner.GetVehicleStatusHistoryAsync(default, default, default, default).ReturnsForAnyArgs(Result.Success<IReadOnlyList<VehicleStatusChangeDto>>([]));
        var own = Guid.NewGuid();
        var vehicle = Guid.NewGuid();
        var proxy = new TenantReportingApiProxy(inner, new TestCurrentUser(UserRole.Operator, own));

        await proxy.GetVehicleStatusHistoryAsync(vehicle, null);
        await inner.Received(1).GetVehicleStatusHistoryAsync(vehicle, own, 200, Arg.Any<CancellationToken>());

        var other = await proxy.GetVehicleStatusHistoryAsync(vehicle, Guid.NewGuid());
        Assert.Equal(ErrorType.NotFound, other.Error.Type);
    }
}
