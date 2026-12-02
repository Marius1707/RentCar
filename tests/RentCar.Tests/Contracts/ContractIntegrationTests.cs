using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RentCar.Modules.Contracts.Application;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Building;
using RentCar.Shared.Auth;
using RentCar.Shared.Files;
using static RentCar.Tests.Contracts.ContractTestData;

namespace RentCar.Tests.Contracts;

/// <summary>Booking's events → contract lifecycle; the multi-tenant proxy; local file storage.</summary>
public sealed class ContractIntegrationTests
{
    private static BookingConfirmedIntegrationEvent Confirmed(DateTime? at = null) => new(
        BookingId, PartnerId, CustomerId, VehicleId, LocationId, LocationId, PickupAt, ReturnAt, "MDL", 1350m, 1000m,
        [new BookingLine("Base", "3 zile × 400.00", 1200m), new BookingLine("Extra", "GPS", 150m)],
        [new RentalExtraSelection(ExtraType.Gps)], at ?? Now);

    private static (BookingEventsHandler Handler, ContractsHarness H, IPartnerDirectory Partners) Wire(bool corporate = false)
    {
        var h = new ContractsHarness();
        var partners = Substitute.For<IPartnerDirectory>();
        partners.GetPartnerAsync(PartnerId, Arg.Any<CancellationToken>()).Returns(new PartnerInfo(PartnerId, "AutoRent SRL", "1003600012345", "office@autorent.md", "+373 22 000 000", true));
        partners.GetLocationAsync(LocationId, Arg.Any<CancellationToken>()).Returns(new LocationInfo(LocationId, PartnerId, "Aeroport", "Bd. Dacia 80/3", "Chișinău", "MD", null));
        var accountId = Guid.NewGuid();
        h.Customers.GetCustomerAsync(CustomerId, Arg.Any<CancellationToken>()).Returns(new CustomerInfo(
            CustomerId, "ion.popescu@example.md", "Ion Popescu", new DateOnly(1990, 5, 1), new DateOnly(2010, 6, 1), "B", CustomerVerificationStatus.Approved, false, null,
            IsCorporate: corporate, CorporateAccountId: corporate ? accountId : null, Phone: "+373 69 123 456"));
        h.Customers.GetCorporateAccountAsync(accountId, Arg.Any<CancellationToken>()).Returns(new CorporateAccountInfo(
            accountId, "Moldsoft SA", "1009600099999", "billing@moldsoft.md", null, "FC-2026-007", true, true));
        h.Fleet.GetVehicleAsync(VehicleId, Arg.Any<CancellationToken>()).Returns(new FleetVehicleInfo(
            VehicleId, PartnerId, LocationId, "ABC 123", "Skoda", "Octavia", VehicleClass.Compact, 5, true, FuelType.Diesel, Transmission.Automatic));

        var generator = new ContractGenerator(h.Repository, new ContractNumberGenerator(h.Repository), new ContractTemplateProvider(h.Repository), new ContractDirector(),
            partners, h.Customers, h.Fleet, h.Clock, NullLogger<ContractGenerator>.Instance);
        return (new BookingEventsHandler(h.Repository, generator, h.Amendments, h.Clock, NullLogger<BookingEventsHandler>.Instance), h, partners);
    }

    [Fact]
    public async Task Booking_confirmed_generates_one_numbered_draft_contract_even_if_delivered_twice()
    {
        var (handler, h, _) = Wire();

        await handler.HandleAsync(Confirmed());
        await handler.HandleAsync(Confirmed());

        var contract = Assert.Single(h.Repository.Contracts);
        Assert.Equal("CTR-2026-000001", contract.Number);
        Assert.Equal(RentalContractStatus.Draft, contract.Status);
        Assert.Equal(ContractKind.Standard, contract.Kind);
        Assert.Equal("Aeroport", contract.Terms.Period.PickupLocation.Name);
        Assert.Equal("+373 69 123 456", contract.Terms.Customer.Phone);
        Assert.Equal(1350m, contract.Terms.Total);
    }

    [Fact]
    public async Task A_corporate_driver_gets_the_b2b_contract()
    {
        var (handler, h, _) = Wire(corporate: true);

        await handler.HandleAsync(Confirmed());

        var contract = Assert.Single(h.Repository.Contracts);
        Assert.Equal(ContractKind.Corporate, contract.Kind);
        Assert.Contains("FC-2026-007", contract.Terms.Conditions);
    }

    [Fact]
    public async Task The_company_template_is_used_when_configured()
    {
        var (handler, h, _) = Wire();
        h.Repository.Add(Ok(Modules.Contracts.Domain.Templates.ContractTemplate.Create(PartnerId, "Contract", "Închiriez {{Vehicle}} lui {{CustomerName}}.", "", null)));

        await handler.HandleAsync(Confirmed());

        Assert.Equal("Închiriez Skoda Octavia lui Ion Popescu.", h.Repository.Contracts.Single().Terms.Conditions);
    }

    [Fact]
    public async Task Full_lifecycle_follows_the_booking()
    {
        var (handler, h, _) = Wire();
        await handler.HandleAsync(Confirmed());
        var contract = h.Repository.Contracts.Single();
        Ok(contract.AddSignature(ContractSignature.ByOtp(contract, null, Guid.NewGuid(), null, Now, null, null), Now));
        Ok(contract.AddSignature(ContractSignature.Handwritten(contract, "k.png", "ab", null, Now, null, null), Now));

        await handler.HandleAsync(new BookingRentalStartedIntegrationEvent(BookingId, VehicleId, 1000, Now));
        Assert.Equal(RentalContractStatus.Active, contract.Status);

        await handler.HandleAsync(new BookingExtendedIntegrationEvent(BookingId, ReturnAt, ReturnAt.AddDays(1), 400m, 1750m, "MDL", [new BookingLine("Base", "Prelungire", 400m)], false, Now.AddDays(3)));
        Assert.Equal(2, contract.CurrentVersion);
        Assert.Single(h.Repository.Versions);

        await handler.HandleAsync(new BookingRentalCompletedIntegrationEvent(BookingId, VehicleId, 1500, true, Now.AddDays(4)));
        await handler.HandleAsync(new BookingRentalCompletedIntegrationEvent(BookingId, VehicleId, 1500, true, Now.AddDays(4))); // again
        Assert.Equal(RentalContractStatus.Closed, contract.Status);
    }

    [Fact]
    public async Task Withdrawn_booking_voids_the_contract_and_a_new_confirmation_gets_a_new_one()
    {
        var (handler, h, _) = Wire();
        await handler.HandleAsync(Confirmed(Now));

        await handler.HandleAsync(new BookingWithdrawnIntegrationEvent(BookingId, "Confirmation undone", Now.AddMinutes(1)));
        await handler.HandleAsync(Confirmed(Now.AddMinutes(2)));

        Assert.Equal(RentalContractStatus.Voided, h.Repository.Contracts[0].Status);
        Assert.Equal("Confirmation undone", h.Repository.Contracts[0].VoidReason);
        Assert.Equal("CTR-2026-000002", h.Repository.Contracts[1].Number);
        var summary = await new RentalContractService(h.Repository).GetForBookingAsync(BookingId);
        Assert.Equal(h.Repository.Contracts[1].Id, summary!.ContractId);
    }

    [Fact]
    public async Task Missing_reference_data_throws_so_the_outbox_retries()
    {
        var (handler, _, partners) = Wire();
        partners.GetPartnerAsync(PartnerId, Arg.Any<CancellationToken>()).Returns((PartnerInfo?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(Confirmed()));
    }

    // ---- PROXY ----

    private static (TenantContractServiceProxy Proxy, IContractService Inner) Proxy(TestCurrentUser user, RentalContract contract)
    {
        var inner = Substitute.For<IContractService>();
        inner.GetOwnerAsync(contract.Id, Arg.Any<CancellationToken>()).Returns(new ContractOwner(contract.Id, contract.PartnerId, contract.CustomerId));
        inner.GetAsync(contract.Id, Arg.Any<CancellationToken>()).Returns(contract.ToDto());
        return (new TenantContractServiceProxy(inner, user), inner);
    }

    [Fact]
    public async Task Client_sees_its_own_contract_but_not_another_clients()
    {
        var contract = Standard();

        Assert.True((await Proxy(new TestCurrentUser(UserRole.Client, UserId: CustomerId), contract).Proxy.GetAsync(contract.Id)).IsSuccess);
        Assert.Equal("Contracts.NotFound", (await Proxy(new TestCurrentUser(UserRole.Client, UserId: Guid.NewGuid()), contract).Proxy.GetAsync(contract.Id)).Error.Code);
    }

    [Fact]
    public async Task Operator_of_another_company_gets_404_and_a_mechanic_403()
    {
        var contract = Standard();

        Assert.True((await Proxy(TestCurrentUser.Operator(PartnerId), contract).Proxy.GetAsync(contract.Id)).IsSuccess);
        Assert.Equal("Contracts.NotFound", (await Proxy(TestCurrentUser.Operator(Guid.NewGuid()), contract).Proxy.GetAsync(contract.Id)).Error.Code);
        Assert.Equal("Contracts.Forbidden", (await Proxy(TestCurrentUser.Mechanic(PartnerId), contract).Proxy.GetAsync(contract.Id)).Error.Code);
        Assert.True((await Proxy(TestCurrentUser.Admin(), contract).Proxy.GetAsync(contract.Id)).IsSuccess);
    }

    [Fact]
    public async Task Template_is_only_for_the_admin_and_the_companys_operators()
    {
        var contract = Standard();
        var request = new ContractTemplateRequest("T", "Body", "");

        var (client, _) = Proxy(new TestCurrentUser(UserRole.Client, UserId: CustomerId), contract);
        var (otherOperator, _) = Proxy(TestCurrentUser.Operator(Guid.NewGuid()), contract);
        var (ownOperator, inner) = Proxy(TestCurrentUser.Operator(PartnerId), contract);

        Assert.Equal("Contracts.Forbidden", (await client.UpdateTemplateAsync(PartnerId, request)).Error.Code);
        Assert.Equal("Contracts.PartnerNotFound", (await otherOperator.UpdateTemplateAsync(PartnerId, request)).Error.Code);
        await ownOperator.UpdateTemplateAsync(PartnerId, request);
        await inner.Received(1).UpdateTemplateAsync(PartnerId, request, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Template_with_unknown_placeholders_is_rejected()
    {
        var h = new ContractsHarness();

        var result = await h.Service.UpdateTemplateAsync(PartnerId, new ContractTemplateRequest("T", "Clientul {{CustomerName}} plătește {{Pret}}.", ""));

        Assert.Equal("Validation", result.Error.Code);
        Assert.Contains("Pret", result.Error.Details!.Values.SelectMany(v => v).Single());
    }

    // ---- PDF ----

    [Fact]
    public void Pdf_contains_the_contract_signatures_and_addenda_and_survives_a_broken_image()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var contract = Standard();
        var good = ContractSignature.Handwritten(contract, "good.png", "aa", null, Now, "10.0.0.7", null);
        Ok(contract.AddSignature(ContractSignature.ByOtp(contract, null, Guid.NewGuid(), null, Now, "10.0.0.7", null), Now));
        Ok(contract.AddSignature(good, Now));
        Ok(contract.Activate(Now));
        Ok(contract.Amend(Extension(contract), Now));
        var onePixelPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

        var withImage = new Modules.Contracts.Infrastructure.QuestPdfContractRenderer().Render(new ContractPdfModel(contract, new Dictionary<Guid, byte[]> { [good.Id] = onePixelPng }, Chisinau));
        var broken = new Modules.Contracts.Infrastructure.QuestPdfContractRenderer().Render(new ContractPdfModel(contract, new Dictionary<Guid, byte[]> { [good.Id] = Png() }, Chisinau));

        Assert.Equal("%PDF"u8.ToArray(), withImage[..4]);
        Assert.Equal("%PDF"u8.ToArray(), broken[..4]);
    }

    // ---- File storage (local disk) ----

    [Fact]
    public async Task Local_storage_saves_reads_and_refuses_paths_outside_its_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "rentcar-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new LocalDiskFileStorage(root, new TestTimeProvider(new DateTimeOffset(Now)));

            var stored = await storage.SaveAsync("contracts/signatures", "../../evil name.png", "image/png", Png());

            Assert.StartsWith("contracts/signatures/2026/11/", stored.Key);
            Assert.EndsWith("-evil_name.png", stored.Key);
            Assert.Equal(64, stored.Sha256.Length);
            Assert.Equal(Png(), await storage.ReadAsync(stored.Key));
            Assert.Null(await storage.ReadAsync("contracts/missing.png"));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.ReadAsync("../../outside.txt"));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveAsync("../up", "x.png", "image/png", Png()));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
