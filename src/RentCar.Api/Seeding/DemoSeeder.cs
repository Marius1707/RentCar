using System.Diagnostics;
using System.Text.RegularExpressions;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Contracts.Application;
using RentCar.Modules.Fleet.Application.Vehicles;
using RentCar.Modules.Fleet.Domain.Vehicles;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Maintenance.Application;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Modules.Partners.Application;
using RentCar.Modules.Payments.Application;
using RentCar.Modules.Pricing.Application;
using RentCar.Modules.Pricing.Domain.Configuration;
using RentCar.Modules.Reporting.Application;
using RentCar.Shared.Auth;
using RentCar.Shared.Contracts;
using RentCar.Shared.Outbox;
using RentCar.Shared.Results;

namespace RentCar.Api.Seeding;

/// <summary>
/// Demo data for Development: 3 companies (Chișinău, Bălți, Cahul), 30 vehicles of every class with documents (some about to
/// expire), prices, seasons, extras, promo codes, staff of every role, clients with loyalty levels and a B2B account, and three
/// months of bookings in every state with contracts, inspections, damages, maintenance and invoices. Everything goes through the
/// modules' public services, in chronological order, with the clock set to each step's moment.
/// </summary>
internal sealed partial class DemoSeeder(
    IServiceProvider services,
    SeedClock clock,
    SeedCurrentUser currentUser,
    CapturedMessages messages,
    IOutboxDrainer outbox,
    ILogger logger)
{
    /// <summary>Password of every demo account (Development only; written in README.md).</summary>
    public const string DemoPassword = "Demo!Rent2026";

    public const string DemoDomain = "demo.rentcar.md";

    private const int HistoryDays = 92;
    private const int FutureDays = 21;
    private const string CardOk = "4242424242424242";
    private const string Png1x1 = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=";

    private static readonly TimeZoneInfo Chisinau = TimeZoneInfo.FindSystemTimeZoneById("Europe/Chisinau");

    private readonly Random _rng = new(20261130);
    private readonly DateTime _realNow = DateTime.UtcNow;
    private readonly List<TimedAction> _timeline = [];
    private readonly List<string> _failures = [];
    private readonly SeedActor _admin = new(Guid.Parse("0193b000-0000-7000-8000-00000000ad01"), UserRole.Admin);
    private readonly Dictionary<string, int> _outcomes = [];
    private int _steps;

    private DateTime Start => _realNow.Date.AddDays(-HistoryDays).AddHours(6);

    // =====================================================================================================================
    // Run
    // =====================================================================================================================

    public async Task<bool> RunAsync()
    {
        var watch = Stopwatch.StartNew();
        clock.Now = Start;

        var existing = await Call(_admin, "check existing demo data", sp => sp.GetRequiredService<IPartnerService>().ListAsync(new PartnerListQuery { Text = "Demo" }));
        if (existing is { TotalCount: > 0 })
        {
            logger.LogWarning("Demo data already exists (companies named \"… Demo\"). Drop the database and run the migrations again to reseed.");
            return false;
        }

        logger.LogInformation("setting up companies, staff, fleet, prices and clients ({Start:dd.MM.yyyy})…", Start);
        var companies = await SetUpCompaniesAsync();
        var clients = await SetUpClientsAsync(companies);
        if (companies.Count != 3 || clients.Count < 10)
        {
            logger.LogError("the set-up failed ({Failures}); nothing more is created.", string.Join("; ", _failures.Take(5)));
            return false;
        }

        PlanHistory(companies, clients);
        logger.LogInformation("{Actions} steps to simulate from {From:dd.MM} to {To:dd.MM.yyyy}…", _timeline.Count, Start, _realNow);

        var ordered = _timeline.OrderBy(a => a.At).ThenBy(a => a.Order).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var action = ordered[i];
            clock.Now = new DateTimeOffset(action.At < _realNow ? action.At : _realNow.AddSeconds(-1), TimeSpan.Zero);
            await action.Run();
            await DrainAsync();
            if (i % 100 == 99) logger.LogInformation("{Done}/{Total} steps ({Date:dd.MM})", i + 1, ordered.Count, action.At);
        }

        clock.Now = DateTimeOffset.UtcNow;
        await DrainAsync();
        await Call(_admin, "rebuild the reporting read model", sp => sp.GetRequiredService<IReportingApi>().RebuildProjectionsAsync());

        logger.LogInformation("Seed done in {Seconds:0} s: {Steps} service calls, {Failed} refused (business rules; listed below), outcomes {Outcomes}.",
            watch.Elapsed.TotalSeconds, _steps, _failures.Count, string.Join(", ", _outcomes.OrderBy(o => o.Key).Select(o => $"{o.Key} {o.Value}")));
        foreach (var failure in _failures.Take(15)) logger.LogInformation("  refused: {Failure}", failure);
        return true;
    }

    // =====================================================================================================================
    // Companies: partner, locations, staff, prices, fleet
    // =====================================================================================================================

    private sealed record CompanySpec(string Key, string Name, string Idno, decimal PriceFactor, (string Name, string City, string Address)[] Locations, string Plate,
        (VehicleClass Class, int Count)[] Fleet, string[] Operators);

    private static readonly CompanySpec[] CompanySpecs =
    [
        new("autorent", "AutoRent Demo SRL", "1003600150011", 1.00m,
            [("Centru", "Chișinău", "bd. Ștefan cel Mare și Sfânt 75"), ("Aeroport", "Chișinău", "bd. Dacia 80/3"), ("Botanica", "Chișinău", "bd. Dacia 22")], "C",
            [(VehicleClass.Economy, 3), (VehicleClass.Compact, 3), (VehicleClass.Suv, 3), (VehicleClass.Premium, 2), (VehicleClass.Van, 1)], ["Ana Ciobanu", "Mihai Rotaru"]),
        new("nordcar", "Nord Car Demo SRL", "1012600250022", 0.95m,
            [("Gara", "Bălți", "str. Ștefan cel Mare 2"), ("Centru", "Bălți", "str. Independenței 12")], "B",
            [(VehicleClass.Economy, 3), (VehicleClass.Compact, 3), (VehicleClass.Suv, 2), (VehicleClass.Premium, 1), (VehicleClass.Van, 1)], ["Elena Munteanu"]),
        new("suddrive", "Sud Drive Demo SRL", "1019600350033", 0.90m,
            [("Centru", "Cahul", "str. Republicii 8"), ("Vama", "Cahul", "str. Vasile Alecsandri 120")], "H",
            [(VehicleClass.Economy, 3), (VehicleClass.Compact, 2), (VehicleClass.Suv, 2), (VehicleClass.Van, 1)], ["Ion Cebotari"])
    ];

    private static readonly Dictionary<VehicleClass, (string Make, string Model, FuelType Fuel, Transmission Gear, int Seats)[]> Models = new()
    {
        [VehicleClass.Economy] = [("Dacia", "Logan", FuelType.Petrol, Transmission.Manual, 5), ("Renault", "Clio", FuelType.Petrol, Transmission.Manual, 5), ("Skoda", "Fabia", FuelType.Petrol, Transmission.Automatic, 5)],
        [VehicleClass.Compact] = [("Skoda", "Octavia", FuelType.Diesel, Transmission.Automatic, 5), ("Toyota", "Corolla", FuelType.Hybrid, Transmission.Automatic, 5), ("Volkswagen", "Golf", FuelType.Petrol, Transmission.Manual, 5)],
        [VehicleClass.Suv] = [("Toyota", "RAV4", FuelType.Hybrid, Transmission.Automatic, 5), ("Dacia", "Duster", FuelType.Diesel, Transmission.Manual, 5), ("Hyundai", "Tucson", FuelType.Diesel, Transmission.Automatic, 5)],
        [VehicleClass.Premium] = [("BMW", "Seria 5", FuelType.Diesel, Transmission.Automatic, 5), ("Mercedes-Benz", "Clasa E", FuelType.Diesel, Transmission.Automatic, 5)],
        [VehicleClass.Van] = [("Volkswagen", "Transporter", FuelType.Diesel, Transmission.Manual, 9), ("Mercedes-Benz", "Vito", FuelType.Diesel, Transmission.Automatic, 8)]
    };

    private static readonly Dictionary<VehicleClass, (decimal Hourly, decimal Daily, decimal Deposit)> Tariffs = new()
    {
        [VehicleClass.Economy] = (60, 450, 3000),
        [VehicleClass.Compact] = (75, 600, 4000),
        [VehicleClass.Suv] = (110, 900, 6000),
        [VehicleClass.Premium] = (180, 1500, 10000),
        [VehicleClass.Van] = (130, 1000, 7000)
    };

    private sealed class Company(CompanySpec spec, Guid partnerId)
    {
        public CompanySpec Spec { get; } = spec;

        public Guid PartnerId { get; } = partnerId;

        public List<Guid> Locations { get; } = [];

        public List<SeedActor> Operators { get; } = [];

        public SeedActor Mechanic { get; set; } = null!;

        public List<Car> Cars { get; } = [];

        public SeedActor Operator(Random rng) => Operators[rng.Next(Operators.Count)];
    }

    private sealed record Car(Guid Id, VehicleClass Class, Company Company, string Label, DateTime BookableUntil);

    private async Task<List<Company>> SetUpCompaniesAsync()
    {
        var companies = new List<Company>();
        var vehicleNo = 0;
        await CreateStaffAsync($"admin@{DemoDomain}", "Admin Demo", UserRole.Admin, null); // 2FA set up at the first sign-in
        foreach (var spec in CompanySpecs)
        {
            var partner = await Call(_admin, $"company {spec.Name}", sp => sp.GetRequiredService<IPartnerService>().CreateAsync(
                new CreatePartnerRequest(spec.Name, spec.Idno, $"office.{spec.Key}@{DemoDomain}", "+373 22 200 300", spec.Operators[0], $"https://{spec.Key}.{DemoDomain}")));
            if (partner is null) continue;
            var company = new Company(spec, partner.Id);

            foreach (var (name, city, address) in spec.Locations)
            {
                var location = await Call(_admin, $"location {city} {name}", sp => sp.GetRequiredService<IPartnerService>().AddLocationAsync(partner.Id,
                    new LocationRequest($"{city} {name}", address, city, "MD", "+373 22 200 301", null, null, null)));
                if (location is not null) company.Locations.Add(location.Id);
            }

            // Staff: operators (2FA set up at their first sign-in) and a mechanic
            var index = 0;
            foreach (var person in spec.Operators)
            {
                var suffix = index++ == 0 ? string.Empty : index.ToString();
                if (await CreateStaffAsync($"operator{suffix}.{spec.Key}@{DemoDomain}", person, UserRole.Operator, partner.Id) is { } id)
                {
                    company.Operators.Add(new SeedActor(id, UserRole.Operator, partner.Id));
                }
            }

            company.Mechanic = new SeedActor(await CreateStaffAsync($"mecanic.{spec.Key}@{DemoDomain}", "Vasile Mecanicul", UserRole.Mechanic, partner.Id) ?? Guid.NewGuid(), UserRole.Mechanic, partner.Id);
            var op = company.Operators.FirstOrDefault() ?? _admin with { PartnerId = partner.Id };

            await SetUpPricesAsync(company, op);

            foreach (var (vehicleClass, count) in spec.Fleet)
            {
                for (var i = 0; i < count; i++)
                {
                    vehicleNo++;
                    var model = Models[vehicleClass][i % Models[vehicleClass].Length];
                    var plate = $"{spec.Plate}{(char)('A' + vehicleNo % 20)}{(char)('B' + vehicleNo % 17)} {100 + vehicleNo * 7:000}";
                    var vehicle = await Call(op, $"vehicle {plate}", sp => sp.GetRequiredService<IVehicleService>().RegisterAsync(new RegisterVehicleRequest(
                        partner.Id, company.Locations[vehicleNo % company.Locations.Count], $"RCDM{companies.Count + 1}{vehicleNo:00}X{_rng.Next(100000000, 999999999)}",
                        plate, model.Make, model.Model, 2019 + vehicleNo % 7, 8_000 + _rng.Next(0, 60_000), model.Fuel, model.Gear, model.Seats, vehicleClass,
                        new[] { "Alb", "Negru", "Gri", "Argintiu", "Albastru" }[vehicleNo % 5], [], vehicleClass >= VehicleClass.Suv ? ["Climatronic", "Senzori parcare"] : ["Aer condiționat"])));
                    if (vehicle is null) continue;
                    company.Cars.Add(new Car(vehicle.Id, vehicleClass, company, $"{plate} {model.Make} {model.Model}", await AddDocumentsAsync(op, vehicle.Id, vehicleNo, vehicleClass)));
                }
            }

            await SetUpMaintenanceAsync(company, op);
            companies.Add(company);
        }

        return companies;
    }

    /// <summary>The fleet's maintenance plan ("X km OR Y months"), the last service of every car (so the dues vary) and an external workshop.</summary>
    private static readonly (string Code, string Name, int Km, int Months, decimal Hours)[] PlanTasks =
    [
        ("OIL", "Schimb ulei și filtre", 15_000, 12, 1.5m),
        ("BRAKES", "Verificare și întreținere frâne", 30_000, 24, 2m)
    ];

    private async Task SetUpMaintenanceAsync(Company company, SeedActor op)
    {
        var api = (IServiceProvider sp) => sp.GetRequiredService<IMaintenanceApi>();
        var today = DateOnly.FromDateTime(Start);
        await Call(op, $"maintenance plan {company.Spec.Name}", sp => api(sp).CreatePlanAsync(company.PartnerId, new PlanRequest("Plan de întreținere flotă", null, null, null, null,
            PlanTasks.Select(t => new PlanTaskRequest(t.Code, t.Name, WorkOrderKind.ScheduledService, t.Km, t.Months, t.Hours, null)).ToList(), today)));
        var (_, city, address) = company.Spec.Locations[0];
        await Call(op, $"workshop {city}", sp => api(sp).CreateWorkshopAsync(company.PartnerId, new WorkshopRequest(
            $"Service Auto {city} Demo", "Sergiu Lungu", "+373 22 400 500", $"service.{company.Spec.Key}@{DemoDomain}", address, 300 + _rng.Next(0, 5) * 25,
            "Caroserie, vopsitorie, geometrie")));

        foreach (var car in company.Cars)
        {
            var mileage = (await Call(op, "vehicle", sp => sp.GetRequiredService<IVehicleService>().GetAsync(car.Id)))?.Mileage ?? 0;
            foreach (var task in PlanTasks)
            {
                // Done some time ago: a few cars cross the interval during the simulated months (due soon / overdue).
                var doneAt = Math.Max(0, mileage - _rng.Next(0, task.Km * 9 / 10));
                await Call(op, $"service record {task.Code}", sp => api(sp).RecordServiceAsync(car.Id,
                    new ServiceRecordRequest(task.Code, today.AddMonths(-_rng.Next(1, task.Months - 4)), doneAt, "Istoric la preluarea în platformă")));
            }
        }
    }

    private async Task<Guid?> CreateStaffAsync(string email, string person, UserRole role, Guid? partnerId)
    {
        var names = person.Split(' ', 2);
        var user = await Call(_admin, $"user {email}", sp => sp.GetRequiredService<IUserService>().CreateStaffAsync(
            new CreateStaffUserRequest(email, DemoPassword, names[0], names.Length > 1 ? names[1] : "Demo", role, partnerId)));
        return user?.Id;
    }

    private async Task SetUpPricesAsync(Company company, SeedActor op)
    {
        var pricing = (IServiceProvider sp) => sp.GetRequiredService<IPricingAdminService>();
        var id = company.PartnerId;
        await Call(op, "pricing policy", sp => pricing(sp).UpdatePolicyAsync(id, new PricingPolicyRequest(
            "MDL", [new DurationTierDto(3, 5), new DurationTierDto(7, 10), new DurationTierDto(14, 15)], 10, 12, 3, 5, 8, 23)));
        foreach (var (vehicleClass, t) in Tariffs)
        {
            await Call(op, $"tariff {vehicleClass}", sp => pricing(sp).CreateTariffAsync(id, new TariffRequest(
                vehicleClass, null, Math.Round(t.Hourly * company.Spec.PriceFactor), Math.Round(t.Daily * company.Spec.PriceFactor), t.Deposit)));
        }

        var year = clock.Now.Year;
        await Call(op, "season winter", sp => pricing(sp).CreateSeasonAsync(id, new SeasonRequest("Sărbători de iarnă", new DateOnly(year, 12, 20), new DateOnly(year + 1, 1, 10), 20)));
        await Call(op, "season summer", sp => pricing(sp).CreateSeasonAsync(id, new SeasonRequest("Sezon estival", new DateOnly(year + 1, 6, 15), new DateOnly(year + 1, 8, 31), 15)));
        await Call(op, "season autumn wine days", sp => pricing(sp).CreateSeasonAsync(id, new SeasonRequest("Ziua Vinului", new DateOnly(year, 10, 1), new DateOnly(year, 10, 7), 12)));

        (ExtraType Type, string Name, ExtraPriceType PriceType, decimal Price)[] extras =
        [
            (ExtraType.Gps, "Navigație GPS", ExtraPriceType.PerDay, 50), (ExtraType.ChildSeat, "Scaun copil", ExtraPriceType.PerDay, 60),
            (ExtraType.AdditionalDriver, "Șofer suplimentar", ExtraPriceType.PerRental, 300), (ExtraType.FullInsurance, "Asigurare completă", ExtraPriceType.PerDay, 150),
            (ExtraType.UnlimitedKm, "Kilometri nelimitați", ExtraPriceType.PerDay, 100), (ExtraType.WinterEquipment, "Echipament de iarnă", ExtraPriceType.PerRental, 200),
            (ExtraType.CrossBorderPermit, "Permis transfrontalier (RO, UA)", ExtraPriceType.PerRental, 500), (ExtraType.AddressDelivery, "Livrare la adresă", ExtraPriceType.PerRental, 250),
            (ExtraType.YoungDriverFee, "Taxă șofer tânăr (sub 23 de ani)", ExtraPriceType.PerDay, 90)
        ];
        foreach (var extra in extras)
        {
            await Call(op, $"extra {extra.Type}", sp => pricing(sp).CreateExtraAsync(id, new ExtraOptionRequest(extra.Type, extra.Name, extra.PriceType, extra.Price)));
        }

        var today = DateOnly.FromDateTime(clock.Now.UtcDateTime);
        await Call(op, "promo BINEVENIT10", sp => pricing(sp).CreatePromoCodeAsync(id, new PromoCodeRequest("BINEVENIT10", PromoDiscountType.Percent, 10, today, today.AddDays(150), 200)));
        await Call(op, "promo TOAMNA300", sp => pricing(sp).CreatePromoCodeAsync(id, new PromoCodeRequest("TOAMNA300", PromoDiscountType.FixedAmount, 300, today, today.AddDays(150), 80)));
    }

    /// <summary>RCA and ITP (CASCO for SUV / Premium). A few vehicles get documents about to expire, one an expired vignette.</summary>
    /// <returns>Last day bookings may end on (the mandatory documents must cover them).</returns>
    private async Task<DateTime> AddDocumentsAsync(SeedActor op, Guid vehicleId, int no, VehicleClass vehicleClass)
    {
        var start = DateOnly.FromDateTime(Start);
        var realToday = DateOnly.FromDateTime(_realNow);
        var rcaUntil = no % 11 == 3 ? realToday.AddDays(6) : start.AddDays(330);   // RCA expiring within a week
        var itpUntil = no % 13 == 5 ? realToday.AddDays(18) : start.AddDays(300);  // ITP expiring within 3 weeks
        var fleet = (IServiceProvider sp) => sp.GetRequiredService<IVehicleService>();

        await Call(op, "RCA", sp => fleet(sp).AddDocumentAsync(vehicleId, new AddVehicleDocumentRequest(VehicleDocumentType.Rca, $"RCA-{no:0000}-26", rcaUntil.AddYears(-1).AddDays(1), rcaUntil)));
        await Call(op, "ITP", sp => fleet(sp).AddDocumentAsync(vehicleId, new AddVehicleDocumentRequest(VehicleDocumentType.Itp, $"ITP-{no:0000}", itpUntil.AddYears(-1).AddDays(1), itpUntil)));
        if (vehicleClass is VehicleClass.Suv or VehicleClass.Premium)
        {
            var cascoUntil = no % 4 == 0 ? realToday.AddDays(25) : start.AddDays(250);
            await Call(op, "CASCO", sp => fleet(sp).AddDocumentAsync(vehicleId, new AddVehicleDocumentRequest(VehicleDocumentType.Casco, $"CASCO-{no:0000}", cascoUntil.AddYears(-1).AddDays(1), cascoUntil)));
        }

        if (no == 7)
        {
            await Call(op, "vignette (expired)", sp => fleet(sp).AddDocumentAsync(vehicleId, new AddVehicleDocumentRequest(VehicleDocumentType.Vignette, "VIN-RO-0007", start.AddDays(-300), realToday.AddDays(-3))));
        }

        var until = rcaUntil < itpUntil ? rcaUntil : itpUntil;
        return until.AddDays(-1).ToDateTime(new TimeOnly(18, 0), DateTimeKind.Utc);
    }

    // =====================================================================================================================
    // Clients: registration with consents, verified documents, photos, B2B account
    // =====================================================================================================================

    private sealed record Client(SeedActor Actor, string Email, string Profile, bool IsCorporate = false);

    private static readonly string[] ClientNames =
    [
        "Victor Rusu", "Maria Popa", "Andrei Lungu", "Cristina Moraru", "Dumitru Ceban", "Natalia Guțu", "Sergiu Bivol", "Olga Țurcan", "Alexandru Cojocaru",
        "Irina Sârbu", "Vlad Ursu", "Diana Melnic", "Radu Bostan", "Tatiana Grosu", "Pavel Botnaru", "Ecaterina Țîcu", "Nicolae Spătaru", "Larisa Vrabie",
        "Gheorghe Cazacu", "Valentina Rotari", "Eugen Croitoru", "Lilia Negru", "Igor Ciobanu", "Aurelia Leahu", "Marin Josan", "Svetlana Bejan", "Dorin Plămădeală",
        "Rodica Gherman", "Iurie Popescu", "Angela Mocanu", "Constantin Pascari", "Elena Turcanu", "Vitalie Balan", "Galina Railean", "Petru Cebanu", "Mariana Lupu",
        "Octavian Dodon", "Silvia Buzu", "Tudor Crețu", "Ludmila Revenco", "Grigore Arnaut", "Doina Țurcanu"
    ];

    /// <summary>How often a client books (weights): a VIP and two frequent clients reach Gold, regulars Silver, the others Bronze.</summary>
    private static readonly Dictionary<string, int> ActivityWeight = new() { ["vip"] = 20, ["frequent"] = 12, ["corporate"] = 4, ["regular"] = 2, ["young"] = 2, ["occasional"] = 1 };

    private async Task<List<Client>> SetUpClientsAsync(IReadOnlyList<Company> companies)
    {
        var clients = new List<Client>();
        var approver = companies.FirstOrDefault()?.Operators.FirstOrDefault() ?? _admin;
        for (var i = 0; i < ClientNames.Length; i++)
        {
            var names = ClientNames[i].Split(' ');
            var email = $"{Ascii(names[0])}.{Ascii(names[1])}@{DemoDomain}".ToLowerInvariant();
            // One young driver (young-driver fee), one premium "VIP" (Gold), the rest 1965 – 2000.
            var born = i switch { 0 => new DateOnly(1979, 3, 14), 7 => new DateOnly(2004, 2, 10), _ => new DateOnly(1965 + i * 2 % 35, 1 + i % 12, 1 + i % 27) };
            var licensed = born.AddYears(i == 7 ? 18 : 19 + i % 6);
            var profile = i switch { 0 => "vip", 1 or 2 => "frequent", 7 => "young", < 15 => "regular", _ => "occasional" };

            var user = await Call(null, $"client {email}", sp => sp.GetRequiredService<IAuthService>().RegisterClientAsync(new RegisterClientRequest(
                email, DemoPassword, names[0], names[1], $"+373 69 {100 + i:000} {200 + i * 3:000}", $"2{(i + 1) * 7_919_191_9L % 1_000_000_000_000:000000000000}",
                born, $"MD{1000 + i * 37:000000}", i % 5 == 0 ? "B,C" : "B", licensed, AcceptTerms: true, AcceptDataProcessing: true, AcceptMarketing: i % 3 == 0)));
            if (user is null) continue;

            var actor = new SeedActor(user.Id, UserRole.Client);
            await Call(approver, $"approve documents of {email}", sp => sp.GetRequiredService<IUserService>().ApproveDocumentsAsync(user.Id));
            if (i % 3 == 1)
            {
                await Call(actor, "identity card photo", sp => sp.GetRequiredService<IPrivacyService>().UploadDocumentPhotoAsync(new DocumentPhotoRequest(DocumentPhotoKind.IdentityCard, Png1x1)));
                await Call(actor, "licence photo", sp => sp.GetRequiredService<IPrivacyService>().UploadDocumentPhotoAsync(new DocumentPhotoRequest(DocumentPhotoKind.DrivingLicense, Png1x1)));
            }

            clients.Add(new Client(actor, email, profile));
        }

        // B2B: a fictitious company with a framework contract and monthly invoicing; two clients drive for it.
        var account = await Call(_admin, "corporate account", sp => sp.GetRequiredService<ICorporateAccountService>().CreateAsync(new CorporateAccountRequest(
            "Agrologistic Demo SRL", "1018600440044", $"contabilitate.agrologistic@{DemoDomain}", "mun. Chișinău, str. Uzinelor 19", "CADRU-2026-014",
            DateOnly.FromDateTime(Start), null)));
        if (account is not null)
        {
            foreach (var index in new[] { 10, 11 }.Where(i => i < clients.Count))
            {
                await Call(_admin, "corporate driver", sp => sp.GetRequiredService<ICorporateAccountService>().AddDriverAsync(account.Id, new CorporateDriverRequest(clients[index].Actor.UserId)));
                clients[index] = clients[index] with { IsCorporate = true, Profile = "corporate" };
            }
        }

        return clients;
    }

    // =====================================================================================================================
    // History plan: per vehicle, consecutive rentals with gaps; maintenance in some gaps
    // =====================================================================================================================

    private enum Outcome { Completed, Active, Confirmed, ConfirmedSigned, Pending, CancelledByClient, CancelledBeforeConfirmation, Rejected, NoShow, Expired }

    private sealed class BookingPlan
    {
        public required Car Car { get; init; }
        public required Client Client { get; init; }
        public required SeedActor Operator { get; init; }
        public required DateTime CreatedAt { get; init; }
        public required DateTime PickupAt { get; init; }
        public required DateTime ReturnAt { get; init; }
        public required Outcome Outcome { get; init; }
        public PaymentMethod Method { get; init; } = PaymentMethod.Card;
        public List<BookingExtraRequest> Extras { get; } = [];
        public string? PromoCode { get; init; }
        public bool Damage { get; init; }
        public bool LateDamage { get; init; }
        public bool Extend { get; init; }
        public bool LowFuel { get; init; }
        public bool LateReturn { get; init; }
        public Guid? BookingId { get; set; }
        public Guid? ReturnInspectionId { get; set; }
    }

    private sealed record TimedAction(DateTime At, int Order, Func<Task> Run);

    private void Schedule(DateTime at, int order, Func<Task> run) => _timeline.Add(new TimedAction(at, order, run));

    private void PlanHistory(IReadOnlyList<Company> companies, IReadOnlyList<Client> clients)
    {
        var cars = companies.SelectMany(c => c.Cars).ToList();
        // Two vehicles end the period in the workshop (open repair orders): no bookings for them in the last days.
        var inWorkshop = cars.Where(c => c.Class != VehicleClass.Premium).OrderBy(_ => _rng.Next()).Take(2).ToHashSet();
        var lateDamages = 0;

        foreach (var car in cars)
        {
            var end = inWorkshop.Contains(car) ? _realNow.AddDays(-3) : _realNow.AddDays(FutureDays);
            if (car.BookableUntil < end) end = car.BookableUntil;
            var t = Start.AddDays(1 + _rng.NextDouble() * 3);
            var notBefore = Start.AddHours(2); // no booking is made while the car is in the workshop (service / damage repair)

            while (true)
            {
                // A scheduled service (or tyres) in a past gap, now and then.
                if (t < _realNow.AddDays(-4) && _rng.NextDouble() < 0.10)
                {
                    PlanMaintenance(car, t, _rng.NextDouble() < 0.5 ? WorkOrderKind.ScheduledService : WorkOrderKind.TireChange);
                    notBefore = t.AddHours(30);
                    t = t.AddDays(2.5);
                }

                var days = car.Class is VehicleClass.Premium or VehicleClass.Suv ? _rng.Next(2, 7) : _rng.Next(1, 6);
                var pickup = LocalTime(t, 8 + _rng.Next(0, 10));
                var ret = pickup.AddDays(days).AddHours(_rng.Next(-2, 3));
                var client = PickClient(clients, car);
                var outcome = PickOutcome(pickup, ret, client);
                var extend = outcome is Outcome.Completed && _rng.NextDouble() < 0.08;
                var damage = outcome is Outcome.Completed && !extend && _rng.NextDouble() < 0.12;
                var effectiveReturn = ret.AddDays(extend ? 1 : 0);
                if (effectiveReturn > end) break;

                var created = pickup.AddHours(-24 * (0.6 + _rng.NextDouble() * 9));
                if (created < notBefore) created = notBefore.AddHours(_rng.NextDouble() * 12);
                if (created > _realNow.AddMinutes(-40)) created = _realNow.AddMinutes(-40 - _rng.Next(0, 600));
                if (created >= pickup.AddMinutes(-60)) { t = effectiveReturn.AddDays(1); continue; }

                var plan = new BookingPlan
                {
                    Car = car, Client = client, Operator = car.Company.Operator(_rng), CreatedAt = created, PickupAt = pickup, ReturnAt = ret, Outcome = outcome,
                    Method = client.IsCorporate ? PaymentMethod.BankTransfer : _rng.NextDouble() < 0.15 ? PaymentMethod.Cash : PaymentMethod.Card,
                    PromoCode = _rng.NextDouble() < 0.12 ? (_rng.NextDouble() < 0.5 ? "BINEVENIT10" : "TOAMNA300") : null,
                    Damage = damage, LateDamage = damage && lateDamages++ < 2, Extend = extend,
                    LowFuel = outcome is Outcome.Completed && _rng.NextDouble() < 0.12, LateReturn = outcome is Outcome.Completed && !extend && _rng.NextDouble() < 0.06
                };
                AddExtras(plan);
                PlanBooking(plan);
                _outcomes[outcome.ToString()] = _outcomes.GetValueOrDefault(outcome.ToString()) + 1;
                if (damage) notBefore = effectiveReturn.AddHours(30);

                t = effectiveReturn.AddDays((damage ? 3 : 0) + 0.4 + _rng.NextDouble() * (car.Class == VehicleClass.Premium ? 5 : 3.5));
                if (t > end) break;
            }

            if (inWorkshop.Contains(car)) PlanOpenRepair(car, _realNow.AddDays(-1.5));
        }

        // Monthly B2B invoices for the previous month, on the 1st (06:00).
        for (var month = new DateTime(Start.Year, Start.Month, 1, 4, 0, 0, DateTimeKind.Utc).AddMonths(1); month < _realNow; month = month.AddMonths(1))
        {
            var previous = month.AddMonths(-1);
            Schedule(month, 0, () => Do(_admin, "monthly B2B invoices", sp => sp.GetRequiredService<IPaymentOperatorService>().IssueMonthlyB2BAsync(new MonthRequest(previous.Year, previous.Month))));
        }
    }

    private Client PickClient(IReadOnlyList<Client> clients, Car car)
    {
        var vip = clients.FirstOrDefault(c => c.Profile == "vip");
        if (car.Class == VehicleClass.Premium && vip is not null && _rng.NextDouble() < 0.6) return vip;
        var eligible = car.Class == VehicleClass.Premium ? clients.Where(c => c.Profile is not "young").ToList() : clients.ToList();
        var pick = _rng.Next(eligible.Sum(c => ActivityWeight[c.Profile]));
        foreach (var client in eligible)
        {
            pick -= ActivityWeight[client.Profile];
            if (pick < 0) return client;
        }

        return eligible[^1];
    }

    private Outcome PickOutcome(DateTime pickup, DateTime ret, Client client)
    {
        var r = _rng.NextDouble();
        if (ret < _realNow.AddHours(-2))
        {
            return r switch
            {
                < 0.70 => Outcome.Completed,
                < 0.78 => Outcome.CancelledByClient,
                < 0.81 => Outcome.CancelledBeforeConfirmation,
                < 0.86 => Outcome.NoShow,
                < 0.90 => Outcome.Rejected,
                < 0.94 when !client.IsCorporate => Outcome.Expired,
                _ => Outcome.Completed
            };
        }

        if (pickup < _realNow.AddHours(-1)) return Outcome.Active;
        if (pickup < _realNow.AddHours(3)) return Outcome.ConfirmedSigned;
        return r switch { < 0.55 => Outcome.Confirmed, < 0.70 => Outcome.ConfirmedSigned, < 0.85 => Outcome.Pending, _ => Outcome.CancelledByClient };
    }

    private void AddExtras(BookingPlan plan)
    {
        (ExtraType Type, double Chance)[] menu =
        [
            (ExtraType.FullInsurance, 0.35), (ExtraType.Gps, 0.30), (ExtraType.ChildSeat, 0.15), (ExtraType.AdditionalDriver, 0.15),
            (ExtraType.UnlimitedKm, 0.12), (ExtraType.WinterEquipment, 0.10), (ExtraType.CrossBorderPermit, 0.06), (ExtraType.AddressDelivery, 0.08)
        ];
        foreach (var (type, chance) in menu)
        {
            if (_rng.NextDouble() < chance) plan.Extras.Add(new BookingExtraRequest(type, type == ExtraType.ChildSeat && _rng.NextDouble() < 0.3 ? 2 : 1));
        }
    }

    // =====================================================================================================================
    // One booking: the steps of its life, each at its own time
    // =====================================================================================================================

    private void PlanBooking(BookingPlan p)
    {
        var client = p.Client.Actor;
        Schedule(p.CreatedAt, 1, () => CreateAsync(p));

        if (p.Outcome == Outcome.Expired)
        {
            Schedule(p.CreatedAt.AddMinutes(20), 2, () => Do(null, "expire holds", async sp =>
            {
                await sp.GetRequiredService<HoldExpirationService>().ExpireDueHoldsAsync();
                return Result.Success();
            }));
            return;
        }

        var decided = p.CreatedAt.AddMinutes(15 + _rng.Next(0, 240));
        if (decided > p.PickupAt.AddMinutes(-50)) decided = p.PickupAt.AddMinutes(-50);
        switch (p.Outcome)
        {
            case Outcome.Pending:
                return;
            case Outcome.Rejected:
                Schedule(decided, 3, () => Booking(p, p.Operator, "reject", (s, id) => s.GetRequiredService<IBookingOperatorService>().RejectAsync(id, new ReasonRequest("Vehicul indisponibil pentru intervalul cerut"))));
                return;
            case Outcome.CancelledBeforeConfirmation:
                Schedule(decided, 3, () => Booking(p, client, "cancel (pending)", (s, id) => s.GetRequiredService<IClientBookingService>().CancelAsync(id, new ReasonRequest("Mi-am schimbat planurile"))));
                return;
        }

        Schedule(decided, 3, () => Booking(p, p.Operator, "confirm", (s, id) => s.GetRequiredService<IBookingOperatorService>().ConfirmAsync(id)));

        if (p.Outcome == Outcome.CancelledByClient)
        {
            var cancelAt = decided.AddHours(1 + _rng.NextDouble() * Math.Max(1, (p.PickupAt - decided).TotalHours - 2));
            Schedule(cancelAt < _realNow ? cancelAt : _realNow.AddMinutes(-5), 4, () => Booking(p, client, "cancel", (s, id) => s.GetRequiredService<IClientBookingService>().CancelAsync(id, new ReasonRequest("Zbor anulat"))));
            return;
        }

        if (p.Outcome == Outcome.Confirmed) return;

        if (p.Outcome == Outcome.NoShow)
        {
            Schedule(p.PickupAt.AddMinutes(45), 5, () => Booking(p, p.Operator, "no-show", (s, id) => s.GetRequiredService<IBookingOperatorService>().MarkNoShowAsync(id)));
            return;
        }

        // Contract: OTP by the client, drawn signature at the counter.
        Schedule(p.PickupAt.AddMinutes(-30), 5, () => SignContractAsync(p));
        if (p.Outcome == Outcome.ConfirmedSigned) return;

        Schedule(p.PickupAt.AddMinutes(_rng.Next(0, 40)), 6, () => StartAsync(p));
        if (p.Extend) Schedule(p.PickupAt.AddHours((p.ReturnAt - p.PickupAt).TotalHours / 2), 7, () =>
            Booking(p, p.Operator, "extend", (s, id) => s.GetRequiredService<IBookingOperatorService>().ExtendAsync(id, new ExtendBookingRequest(p.ReturnAt.AddDays(1)))));
        if (p.Outcome == Outcome.Active) return;

        var finishAt = p.ReturnAt.AddDays(p.Extend ? 1 : 0).AddMinutes(p.LateReturn ? 150 + _rng.Next(0, 120) : -_rng.Next(0, 90));
        Schedule(finishAt, 8, () => FinishAsync(p));
        if (p.Damage) Schedule(finishAt.AddHours(20), 9, () => CompleteRepairAsync(p.Car));
        if (p.LateDamage) Schedule(finishAt.AddHours(6), 9, () => LateDamageAsync(p));
    }

    private async Task CreateAsync(BookingPlan p)
    {
        var booking = await Call(p.Client.Actor, $"book {p.Car.Label}", sp => sp.GetRequiredService<IClientBookingService>().CreateAsync(new CreateBookingRequest(
            p.Car.Id, p.PickupAt, p.ReturnAt, null, p.Extras, p.PromoCode)));
        if (booking is null) return;
        p.BookingId = booking.Id;
        if (p.Outcome == Outcome.Expired) return;

        await Call(p.Client.Actor, "pay", sp => sp.GetRequiredService<IClientBookingService>().PayAsync(booking.Id,
            new PayBookingRequest(p.Method, p.Method == PaymentMethod.Card ? CardOk : null)));
    }

    private async Task SignContractAsync(BookingPlan p)
    {
        if (p.BookingId is not { } bookingId) return;
        var contract = await Call(p.Client.Actor, "contract", sp => sp.GetRequiredService<IContractService>().GetForBookingAsync(bookingId));
        if (contract is null) return;

        var challenge = await Call(p.Client.Actor, "contract OTP", sp => sp.GetRequiredService<IContractService>().RequestOtpAsync(contract.Id, new RequestOtpRequest()));
        var code = messages.Last(m => m.Topic == NotificationTopics.Otp && m.Body.Contains(contract.Number)) is { } message ? OtpCode().Match(message.Body).Groups[1].Value : null;
        if (challenge is null || string.IsNullOrEmpty(code)) return;

        var context = new SignatureContext("10.10.0.21", "RentCar demo (seed)");
        await Call(p.Client.Actor, "contract signed (OTP)", sp => sp.GetRequiredService<IContractService>().SignWithOtpAsync(contract.Id, new SignWithOtpRequest(challenge.ChallengeId, code), context));
        await Call(p.Operator, "drawn signature", sp => sp.GetRequiredService<IContractService>().AddHandwrittenSignatureAsync(contract.Id, new HandwrittenSignatureRequest(Png1x1), context));
    }

    private async Task StartAsync(BookingPlan p)
    {
        if (p.BookingId is not { } bookingId) return;
        if (p.Method == PaymentMethod.Cash)
        {
            // Cash at the counter: the operator confirms it before the handover.
            var pending = await Call(p.Operator, "pending payments", sp => sp.GetRequiredService<IPaymentOperatorService>().ListPendingPaymentsAsync(p.Car.Company.PartnerId));
            foreach (var payment in pending?.Where(x => x.BookingId == bookingId) ?? [])
            {
                await Call(p.Operator, "cash received", sp => sp.GetRequiredService<IPaymentOperatorService>().ConfirmPaymentAsync(payment.Id));
            }
        }

        var mileage = await MileageAsync(p);
        await Booking(p, p.Operator, "handover", (s, id) => s.GetRequiredService<IBookingOperatorService>().StartRentalAsync(id,
            new StartRentalRequest(mileage, 100, null, PaymentMethod.Card, CardOk)));
    }

    private async Task FinishAsync(BookingPlan p)
    {
        if (p.BookingId is not { } bookingId) return;
        var mileage = await MileageAsync(p) + _rng.Next(120, 260) * Math.Max(1, (int)(p.ReturnAt - p.PickupAt).TotalDays);
        var fuel = p.LowFuel ? 55 + _rng.Next(0, 25) : 100;

        if (p.Damage)
        {
            // Detailed return inspection by the mechanic: a new damage → damage case → estimate → approval.
            var mechanic = p.Car.Company.Mechanic;
            var inspections = (IServiceProvider sp) => sp.GetRequiredService<IInspectionApi>();
            var inspection = await Call(mechanic, "return inspection", sp => inspections(sp).CreateAsync(new CreateInspectionRequest(InspectionKind.Return, bookingId, null)));
            if (inspection is not null)
            {
                p.ReturnInspectionId = inspection.Id;
                var (zone, component, type, severity, text) = Damages[_rng.Next(Damages.Length)];
                await Call(mechanic, "damage", sp => inspections(sp).AddDamageAsync(inspection.Id, new AddDamageRequest(zone, component, type, severity, text, [])));
                await Call(mechanic, "readings", sp => inspections(sp).RecordReadingsAsync(inspection.Id, new ReadingsRequest(mileage, fuel, true, null)));
                await Call(mechanic, "inspection completed", sp => inspections(sp).CompleteAsync(inspection.Id));
                await DrainAsync();
                var cases = await Call(p.Operator, "damage cases", sp => inspections(sp).ListCasesAsync(new DamageCaseFilter(BookingId: bookingId)));
                foreach (var damageCase in cases ?? [])
                {
                    await Call(mechanic, "estimate", sp => inspections(sp).EstimateCaseAsync(damageCase.Id, new EstimateRequest(300 + _rng.Next(0, 18) * 100, "Vopsitorie + manoperă")));
                    await Call(p.Operator, "approve", sp => inspections(sp).ApproveCaseAsync(damageCase.Id, new ApproveRequest(null)));
                }
            }
        }

        await Booking(p, p.Operator, "return", (s, id) => s.GetRequiredService<IBookingOperatorService>().FinishRentalAsync(id,
            new FinishRentalRequest(mileage, fuel, _rng.NextDouble() > 0.05, _rng.NextDouble() < 0.03 ? 400 : 0, null)));
    }

    private static readonly (VehicleZone, VehicleComponent, DamageType, int, string)[] Damages =
    [
        (VehicleZone.Rear, VehicleComponent.RearBumper, DamageType.Dent, 2, "Lovitură ușoară în bara spate"),
        (VehicleZone.Front, VehicleComponent.FrontBumper, DamageType.Scratch, 1, "Zgârietură pe bara față"),
        (VehicleZone.Left, VehicleComponent.FrontDoor, DamageType.Scratch, 2, "Zgârietură pe ușa șoferului"),
        (VehicleZone.Front, VehicleComponent.Windshield, DamageType.Crack, 3, "Fisură în parbriz de la o pietricică"),
        (VehicleZone.Right, VehicleComponent.Mirror, DamageType.Crack, 2, "Oglindă dreapta crăpată")
    ];

    private async Task LateDamageAsync(BookingPlan p)
    {
        if (p.ReturnInspectionId is not { } inspectionId) return;
        var inspections = (IServiceProvider sp) => sp.GetRequiredService<IInspectionApi>();
        var mechanic = p.Car.Company.Mechanic;
        var damageCase = await Call(mechanic, "late damage", sp => inspections(sp).ReportLateDamageAsync(inspectionId,
            new AddDamageRequest(VehicleZone.Interior, VehicleComponent.DriverSeat, DamageType.Crack, 2, "Tapițerie ruptă, constatată la curățenie", [])));
        if (damageCase is null) return;
        await Call(mechanic, "late damage estimate", sp => inspections(sp).EstimateCaseAsync(damageCase.Id, new EstimateRequest(450, null)));
        await Call(p.Operator, "late damage approved", sp => inspections(sp).ApproveCaseAsync(damageCase.Id, new ApproveRequest(null)));
    }

    // =====================================================================================================================
    // Maintenance
    // =====================================================================================================================

    private sealed class Holder
    {
        public Guid? Id { get; set; }
    }

    private void PlanMaintenance(Car car, DateTime at, WorkOrderKind kind)
    {
        var order = new Holder();
        Schedule(at, 1, async () => order.Id = (await OpenWorkOrderAsync(car, kind, kind == WorkOrderKind.TireChange ? "Schimb anvelope de iarnă" : "Revizie periodică (ulei, filtre)"))?.Id);
        Schedule(at.AddHours(26), 1, () => order.Id is { } id ? CloseWorkOrderAsync(car, id) : Task.CompletedTask);
        _outcomes["Maintenance"] = _outcomes.GetValueOrDefault("Maintenance") + 1;
    }

    private void PlanOpenRepair(Car car, DateTime at)
    {
        Schedule(at, 1, async () =>
        {
            var order = await OpenWorkOrderAsync(car, WorkOrderKind.Repair, "Zgomot la suspensie, față");
            if (order is { CurrentStep: WorkOrderStep.Diagnose }) await Call(car.Company.Mechanic, "diagnosis", sp => sp.GetRequiredService<IMaintenanceApi>().DiagnoseAsync(order.Id, new DiagnosisRequest("Bucșe bascule uzate")));
        });
        _outcomes["InWorkshopNow"] = _outcomes.GetValueOrDefault("InWorkshopNow") + 1;
    }

    private async Task<WorkOrderDto?> OpenWorkOrderAsync(Car car, WorkOrderKind kind, string title)
    {
        var mechanic = car.Company.Mechanic;
        var api = (IServiceProvider sp) => sp.GetRequiredService<IMaintenanceApi>();
        // A periodic service is the plan's oil task: closing it records the service and moves the next due date.
        var task = kind == WorkOrderKind.ScheduledService ? "OIL" : null;
        var order = await Call(mechanic, $"work order {kind}", sp => api(sp).CreateWorkOrderAsync(new CreateWorkOrderRequest(kind, car.Id, title, null, null, null, 2, task)));
        if (order is null) return null;
        if (order.CurrentStep == WorkOrderStep.ScheduleWorkshop)
        {
            await Call(mechanic, "assign", sp => api(sp).AssignAsync(order.Id, new AssignmentRequest(null, mechanic.UserId, null)));
        }

        return order;
    }

    /// <summary>Parts, labour, quality-check inspection, close (Template Method steps through the public API).</summary>
    private async Task CloseWorkOrderAsync(Car car, Guid orderId)
    {
        var mechanic = car.Company.Mechanic;
        var api = (IServiceProvider sp) => sp.GetRequiredService<IMaintenanceApi>();
        var order = await Call(mechanic, "work order", sp => api(sp).GetWorkOrderAsync(orderId));
        if (order is null) return;
        if (order.CurrentStep == WorkOrderStep.Diagnose)
        {
            await Call(mechanic, "diagnosis", sp => api(sp).DiagnoseAsync(orderId, new DiagnosisRequest(order.Kind == WorkOrderKind.DamageRepair ? "Îndreptare și vopsire" : "Piesă uzată")));
        }

        await Call(mechanic, "part", sp => api(sp).AddPartAsync(orderId, new PartRequest(order.Kind == WorkOrderKind.TireChange ? "Echilibrare roți" : "Set piese", null, 1, 250 + _rng.Next(0, 12) * 100)));
        var reported = await Call(mechanic, "labour", sp => api(sp).ReportWorkAsync(orderId, new WorkReportRequest(1 + _rng.Next(0, 4) * 0.5m, "Lucrare efectuată")));
        if (reported?.QualityInspectionId is not { } qc) return;

        var mileage = (await Call(mechanic, "vehicle", sp => sp.GetRequiredService<IVehicleService>().GetAsync(car.Id)))?.Mileage ?? 0;
        var inspections = (IServiceProvider sp) => sp.GetRequiredService<IInspectionApi>();
        await Call(mechanic, "QC readings", sp => inspections(sp).RecordReadingsAsync(qc, new ReadingsRequest(mileage + 5, 90, true, null)));
        await Call(mechanic, "QC checklist", sp => inspections(sp).AnswerChecklistAsync(qc, new ChecklistRequest([new ChecklistAnswer("TECH_BRAKES", ChecklistResult.Ok, null)])));
        await Call(mechanic, "QC completed", sp => inspections(sp).CompleteAsync(qc));
        await Call(mechanic, "advance", sp => api(sp).AdvanceAsync(orderId));
    }

    /// <summary>The DamageRepair order opened automatically from an approved damage case: closed the next day.</summary>
    private async Task CompleteRepairAsync(Car car)
    {
        var orders = await Call(car.Company.Mechanic, "repair orders", sp => sp.GetRequiredService<IMaintenanceApi>().ListWorkOrdersAsync(
            new WorkOrderFilter(car.Company.PartnerId, car.Id, Kind: WorkOrderKind.DamageRepair)));
        foreach (var order in orders?.Where(o => o.Status is not (WorkOrderStatus.Closed or WorkOrderStatus.Cancelled)) ?? [])
        {
            if (order.CurrentStep == WorkOrderStep.ScheduleWorkshop)
            {
                await Call(car.Company.Mechanic, "assign", sp => sp.GetRequiredService<IMaintenanceApi>().AssignAsync(order.Id, new AssignmentRequest(null, car.Company.Mechanic.UserId, null)));
            }

            await CloseWorkOrderAsync(car, order.Id);
        }
    }

    // =====================================================================================================================
    // Plumbing
    // =====================================================================================================================

    private async Task<int> MileageAsync(BookingPlan p)
    {
        var booking = await Call(p.Operator, "booking", sp => sp.GetRequiredService<IBookingOperatorService>().GetAsync(p.BookingId!.Value));
        var vehicleId = booking?.VehicleId ?? p.Car.Id; // the Mediator may have moved the booking to another car
        return (await Call(p.Operator, "vehicle", sp => sp.GetRequiredService<IVehicleService>().GetAsync(vehicleId)))?.Mileage ?? 0;
    }

    private Task Booking(BookingPlan p, SeedActor? actor, string what, Func<IServiceProvider, Guid, Task<Result<BookingDto>>> call) =>
        p.BookingId is { } id ? Call(actor, $"{what} {p.Car.Label}", sp => call(sp, id)) : Task.CompletedTask;

    private async Task<T?> Call<T>(SeedActor? actor, string what, Func<IServiceProvider, Task<Result<T>>> call) where T : class
    {
        _steps++;
        currentUser.Act(actor);
        await using var scope = services.CreateAsyncScope();
        try
        {
            var result = await call(scope.ServiceProvider);
            if (result.IsSuccess) return result.Value;
            _failures.Add($"{clock.Now:dd.MM HH:mm} {what}: {result.Error.Code}");
            return null;
        }
        catch (Exception ex)
        {
            _failures.Add($"{clock.Now:dd.MM HH:mm} {what}: {ex.GetType().Name} {ex.Message}");
            logger.LogDebug(ex, "Seed step {What} threw", what);
            return null;
        }
        finally
        {
            currentUser.Act(null);
        }
    }

    private Task Do(SeedActor? actor, string what, Func<IServiceProvider, Task<Result>> call) =>
        Call<object>(actor, what, async sp =>
        {
            var result = await call(sp);
            return result.IsSuccess ? Result.Success<object>(true) : Result.Failure<object>(result.Error);
        });

    private Task Do<T>(SeedActor? actor, string what, Func<IServiceProvider, Task<Result<T>>> call) =>
        Call<object>(actor, what, async sp =>
        {
            var result = await call(sp);
            return result.IsSuccess ? Result.Success<object>(result.Value!) : Result.Failure<object>(result.Error);
        });

    private async Task DrainAsync()
    {
        currentUser.Act(null); // outbox handlers run as background work, without a signed-in user
        try
        {
            await outbox.DrainAllAsync();
        }
        catch (Exception ex)
        {
            _failures.Add($"{clock.Now:dd.MM HH:mm} outbox: {ex.Message}");
        }
    }

    /// <summary>A local (Chișinău) hour on the day of <paramref name="utc"/>, as UTC.</summary>
    private static DateTime LocalTime(DateTime utc, int hour)
    {
        var localDay = TimeZoneInfo.ConvertTimeFromUtc(utc, Chisinau).Date;
        return TimeZoneInfo.ConvertTimeToUtc(localDay.AddHours(hour), Chisinau);
    }

    private static string Ascii(string text) =>
        text.Replace("ă", "a").Replace("â", "a").Replace("î", "i").Replace("ș", "s").Replace("ț", "t").Replace("Ț", "T").Replace("Ș", "S");

    [GeneratedRegex(@"este (\d{6})")]
    private static partial Regex OtpCode();
}
