using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Contracts.Application;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Building;
using RentCar.Modules.Contracts.Domain.Signing;
using RentCar.Modules.Contracts.Domain.Templates;
using RentCar.Modules.Contracts.Domain.Versioning;
using RentCar.Shared.Files;
using RentCar.Shared.Results;

namespace RentCar.Tests.Contracts;

internal static class ContractTestData
{
    public static readonly DateTime Now = new(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime PickupAt = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);  // 10:00 in Chisinau (UTC+2)
    public static readonly DateTime ReturnAt = new(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);
    public static readonly Guid PartnerId = Guid.Parse("0193a1b2-0000-7000-8000-00000000c0aa");
    public static readonly Guid BookingId = Guid.Parse("0193a1b2-0000-7000-8000-00000000c0bb");
    public static readonly Guid CustomerId = Guid.Parse("0193a1b2-0000-7000-8000-00000000c0cc");
    public static readonly Guid VehicleId = Guid.Parse("0193a1b2-0000-7000-8000-00000000c0dd");
    public static readonly Guid LocationId = Guid.Parse("0193a1b2-0000-7000-8000-00000000c0ee");
    public static readonly TimeZoneInfo Chisinau = TimeZoneInfo.FindSystemTimeZoneById("Europe/Chisinau");

    public static readonly ContractCompany Company = new(PartnerId, "AutoRent SRL", "1003600012345", "office@autorent.md", "+373 22 000 000");
    public static readonly ContractCustomer Customer = new(CustomerId, "Ion Popescu", "ion.popescu@example.md", "+373 69 123 456", new DateOnly(1990, 5, 1), "B", new DateOnly(2010, 6, 1));
    public static readonly ContractVehicle Vehicle = new(VehicleId, "Skoda", "Octavia", "ABC 123", VehicleClass.Compact, FuelType.Diesel, Transmission.Automatic, 5);
    public static readonly ContractVehicle OtherVehicle = new(Guid.Parse("0193a1b2-0000-7000-8000-00000000c0ff"), "VW", "Golf", "XYZ 789", VehicleClass.Compact, FuelType.Petrol, Transmission.Manual, 5);
    public static readonly ContractLocation Location = new(LocationId, "Aeroport", "Bd. Dacia 80/3, Chișinău");
    public static readonly ContractCorporateClient Corporate = new(Guid.NewGuid(), "Moldsoft SA", "1009600099999", "billing@moldsoft.md", "str. Puskin 1", "FC-2026-007", MonthlyBilling: true);

    public static ContractSource Source(string number = "CTR-2026-000001", int sequence = 1) => new(
        BookingId, Now, number, 2026, sequence, Company, Customer, Vehicle,
        new ContractPeriod(PickupAt, ReturnAt, Location, Location),
        "MDL",
        [new ContractPriceLine("Base", "3 zile × 400.00", 1200m), new ContractPriceLine("Extra", "GPS", 150m)],
        1350m,
        [new ContractExtra(ExtraType.Gps, 1)],
        1000m,
        ContractTemplate.DefaultBody,
        ContractTemplate.DefaultCorporateClause,
        Chisinau);

    public static RentalContract Standard() => Ok(new ContractDirector().BuildStandard(new RentalContractBuilder(), Source(), Now));

    public static RentalContract CorporateContract() => Ok(new ContractDirector().BuildCorporate(new RentalContractBuilder(), Source(), Corporate, Now));

    /// <summary>Extension by one day (+400 MDL).</summary>
    public static PreparedAddendum Extension(RentalContract contract, string source = "return:1", int days = 1, decimal price = 400m) =>
        Ok(new ContractDirector().BuildReturnChangeAddendum(
            new AddendumBuilder(), contract, contract.Terms.Period.ReturnAt.AddDays(days), price,
            [new ContractPriceLine("Base", $"Prelungire: {days} zi × 400.00", price)], contract.Terms.Total + price, source, Chisinau, Now));

    public static T Ok<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null);
        return result.Value;
    }

    public static void Ok(Result result) => Assert.True(result.IsSuccess, result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null);

    /// <summary>The smallest valid PNG header + a few bytes (the storage and the domain only check the header).</summary>
    public static byte[] Png() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];
}

internal sealed class InMemoryContractsRepository : IContractsRepository
{
    public List<RentalContract> Contracts { get; } = [];

    public List<ContractSequence> Sequences { get; } = [];

    public List<ContractTemplate> Templates { get; } = [];

    public List<ContractMemento> Versions { get; } = [];

    public List<OtpChallenge> Challenges { get; } = [];

    public int Saves { get; private set; }

    public Task<RentalContract?> GetAsync(Guid contractId, CancellationToken ct = default) => Task.FromResult(Contracts.FirstOrDefault(c => c.Id == contractId));

    public Task<RentalContract?> GetCurrentForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        Task.FromResult(Contracts.Where(c => c.BookingId == bookingId && c.Status != RentalContractStatus.Voided).OrderByDescending(c => c.GeneratedAt).FirstOrDefault());

    public Task<RentalContract?> GetLatestForBookingAsync(Guid bookingId, CancellationToken ct = default) =>
        Task.FromResult(Contracts.Where(c => c.BookingId == bookingId).OrderByDescending(c => c.GeneratedAt).FirstOrDefault());

    public Task<bool> ExistsForConfirmationAsync(Guid bookingId, DateTime confirmedAt, CancellationToken ct = default) =>
        Task.FromResult(Contracts.Any(c => c.BookingId == bookingId && c.SourceConfirmedAt == confirmedAt));

    public void Add(RentalContract contract) => Contracts.Add(contract);

    public Task<ContractSequence?> GetSequenceAsync(Guid partnerId, int year, CancellationToken ct = default) =>
        Task.FromResult(Sequences.FirstOrDefault(s => s.PartnerId == partnerId && s.Year == year));

    public void Add(ContractSequence sequence) => Sequences.Add(sequence);

    public Task<ContractTemplate?> GetTemplateAsync(Guid partnerId, CancellationToken ct = default) => Task.FromResult(Templates.FirstOrDefault(t => t.PartnerId == partnerId));

    public void Add(ContractTemplate template) => Templates.Add(template);

    public Task<ContractHistory> GetHistoryAsync(Guid contractId, CancellationToken ct = default) =>
        Task.FromResult(new ContractHistory(contractId, Versions.Where(v => v.ContractId == contractId)));

    public void AddVersions(ContractHistory history) => Versions.AddRange(history.Added.Where(m => !Versions.Contains(m)));

    public Task<OtpChallenge?> GetChallengeAsync(Guid challengeId, CancellationToken ct = default) => Task.FromResult(Challenges.FirstOrDefault(c => c.Id == challengeId));

    public Task<IReadOnlyList<OtpChallenge>> ListPendingChallengesAsync(Guid contractId, Guid? addendumId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<OtpChallenge>>(Challenges.Where(c => c.ContractId == contractId && c.AddendumId == addendumId && c.Status == OtpStatus.Pending).ToList());

    public Task<IReadOnlyList<DateTime>> ListChallengeIssueTimesAsync(Guid contractId, DateTime sinceUtc, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DateTime>>(Challenges.Where(c => c.ContractId == contractId && c.IssuedAt > sinceUtc).Select(c => c.IssuedAt).Order().ToList());

    public void Add(OtpChallenge challenge) => Challenges.Add(challenge);

    public List<DocumentSignature> DocumentSignatures { get; } = [];

    public Task<IReadOnlyList<DateTime>> ListDocumentChallengeIssueTimesAsync(string documentType, Guid documentId, DateTime sinceUtc, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DateTime>>(Challenges.Where(c => c.IsFor(documentType, documentId) && c.IssuedAt > sinceUtc).Select(c => c.IssuedAt).Order().ToList());

    public Task<IReadOnlyList<OtpChallenge>> ListPendingDocumentChallengesAsync(string documentType, Guid documentId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<OtpChallenge>>(Challenges.Where(c => c.IsFor(documentType, documentId) && c.Status == OtpStatus.Pending).ToList());

    public Task<DocumentSignature?> GetDocumentSignatureAsync(string documentType, Guid documentId, string contentHash, DocumentSignatureMethod method, CancellationToken ct = default) =>
        Task.FromResult(DocumentSignatures.FirstOrDefault(s => s.DocumentType == documentType && s.DocumentId == documentId && s.ContentHash == contentHash && s.Method == method));

    public void Add(DocumentSignature signature) => DocumentSignatures.Add(signature);

    public Task<Result> SaveChangesAsync(CancellationToken ct = default)
    {
        Saves++;
        return Task.FromResult(Result.Success());
    }
}

/// <summary>Contracts application services wired with the in-memory repository and substitutes for the other modules.</summary>
internal sealed class ContractsHarness
{
    public ContractsHarness(TestCurrentUser? user = null)
    {
        Time = new TestTimeProvider(ContractTestData.Now);
        Clock = TestClocks.Chisinau(Time);
        CurrentUser = user ?? new TestCurrentUser(Shared.Auth.UserRole.Operator, ContractTestData.PartnerId);
        Codes.Generate().Returns("123456");
        Notifications.SendAsync(default!).ReturnsForAnyArgs(Result.Success());
        Files.SaveAsync(default!, default!, default!, default).ReturnsForAnyArgs(c =>
            new StoredFile($"contracts/signatures/{Guid.NewGuid():N}.png", "image/png", c.ArgAt<ReadOnlyMemory<byte>>(3).Length, "ab12"));
        Fleet.GetVehicleAsync(ContractTestData.OtherVehicle.VehicleId, Arg.Any<CancellationToken>()).Returns(new FleetVehicleInfo(
            ContractTestData.OtherVehicle.VehicleId, ContractTestData.PartnerId, ContractTestData.LocationId, "XYZ 789", "VW", "Golf", VehicleClass.Compact, 5, true));
        Renderer.Render(default!).ReturnsForAnyArgs([0x25, 0x50, 0x44, 0x46]); // "%PDF"

        var options = Options.Create(new ContractsOptions());
        Signing = new ContractSigningService(Repository, Codes, Notifications, Customers, Files, CurrentUser, Clock, options, NullLogger<ContractSigningService>.Instance);
        Amendments = new ContractAmendmentService(Repository, new ContractDirector(), Fleet, Clock, NullLogger<ContractAmendmentService>.Instance);
        Documents = new ContractDocumentService(Renderer, Files, Notifications, Clock, NullLogger<ContractDocumentService>.Instance);
        Service = new ContractService(Repository, Signing, Documents, new ContractTemplateProvider(Repository),
            new RequestOtpRequestValidator(), new SignWithOtpRequestValidator(), new HandwrittenSignatureRequestValidator(), new ContractTemplateRequestValidator(), CurrentUser);
    }

    public InMemoryContractsRepository Repository { get; } = new();
    public IOtpCodeGenerator Codes { get; } = Substitute.For<IOtpCodeGenerator>();
    public INotificationSender Notifications { get; } = Substitute.For<INotificationSender>();
    public ICustomerDirectory Customers { get; } = Substitute.For<ICustomerDirectory>();
    public IFleetDirectory Fleet { get; } = Substitute.For<IFleetDirectory>();
    public IFileStorage Files { get; } = Substitute.For<IFileStorage>();
    public IContractPdfRenderer Renderer { get; } = Substitute.For<IContractPdfRenderer>();
    public TestTimeProvider Time { get; }
    public Shared.Time.IClock Clock { get; }
    public TestCurrentUser CurrentUser { get; }
    public ContractSigningService Signing { get; }
    public ContractAmendmentService Amendments { get; }
    public ContractDocumentService Documents { get; }
    public ContractService Service { get; }

    public static readonly SignatureContext Device = new("10.0.0.7", "Tablet/1.0");

    public RentalContract Store(RentalContract contract)
    {
        Repository.Add(contract);
        return contract;
    }
}
