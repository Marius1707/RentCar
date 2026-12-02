using Microsoft.Extensions.Logging;
using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Building;
using RentCar.Modules.Contracts.Domain.Templates;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Contracts.Application;

public sealed class ContractNumberGenerator(IContractsRepository repository)
{
    public async Task<(string Number, int Sequence)> NextAsync(Guid partnerId, int year, CancellationToken cancellationToken)
    {
        var sequence = await repository.GetSequenceAsync(partnerId, year, cancellationToken);
        if (sequence is null)
        {
            sequence = new ContractSequence(partnerId, year);
            repository.Add(sequence);
        }

        return sequence.Next();
    }
}

/// <summary>The company's template, or the platform default.</summary>
public sealed class ContractTemplateProvider(IContractsRepository repository)
{
    public async Task<(ContractTemplate Template, bool IsDefault)> GetAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        await repository.GetTemplateAsync(partnerId, cancellationToken) is { } own ? (own, false) : (ContractTemplate.CreateDefault(partnerId), true);
}

/// <summary>
/// Booking Confirmed → Draft contract. Gathers the parties, the vehicle and the locations from the other modules'
/// directories, picks the recipe (standard or B2B) and lets the <see cref="ContractDirector"/> drive the builder.
/// Idempotent: a second delivery of the same event finds the contract already there.
/// </summary>
public sealed class ContractGenerator(
    IContractsRepository repository,
    ContractNumberGenerator numbers,
    ContractTemplateProvider templates,
    ContractDirector director,
    IPartnerDirectory partners,
    ICustomerDirectory customers,
    IFleetDirectory fleet,
    IClock clock,
    ILogger<ContractGenerator> logger)
{
    public async Task<Result<RentalContract?>> GenerateAsync(BookingConfirmedIntegrationEvent e, CancellationToken cancellationToken = default)
    {
        if (await repository.ExistsForConfirmationAsync(e.BookingId, e.OccurredOnUtc, cancellationToken))
        {
            return Result.Success<RentalContract?>(null); // already generated (event delivered again)
        }

        if (await repository.GetCurrentForBookingAsync(e.BookingId, cancellationToken) is { } current)
        {
            logger.LogWarning("Booking {BookingId} already has contract {Number} ({Status}); no new contract generated", e.BookingId, current.Number, current.Status);
            return Result.Success<RentalContract?>(null);
        }

        // Missing reference data is not transient for long: throwing lets the outbox retry, then dead-letter.
        var partner = await partners.GetPartnerAsync(e.PartnerId, cancellationToken) ?? throw Missing("partner", e.PartnerId);
        var customer = await customers.GetCustomerAsync(e.CustomerId, cancellationToken) ?? throw Missing("customer", e.CustomerId);
        var vehicle = await fleet.GetVehicleAsync(e.VehicleId, cancellationToken) ?? throw Missing("vehicle", e.VehicleId);
        var pickup = await partners.GetLocationAsync(e.PickupLocationId, cancellationToken) ?? throw Missing("location", e.PickupLocationId);
        var dropOff = e.ReturnLocationId == e.PickupLocationId ? pickup
            : await partners.GetLocationAsync(e.ReturnLocationId, cancellationToken) ?? throw Missing("location", e.ReturnLocationId);
        var corporate = customer.IsCorporate && customer.CorporateAccountId is { } accountId
            ? await customers.GetCorporateAccountAsync(accountId, cancellationToken)
            : null;

        var (template, _) = await templates.GetAsync(e.PartnerId, cancellationToken);
        var year = clock.ToLocal(e.OccurredOnUtc).Year;
        var (number, sequence) = await numbers.NextAsync(e.PartnerId, year, cancellationToken);

        var source = new ContractSource(
            e.BookingId, e.OccurredOnUtc, number, year, sequence,
            new ContractCompany(partner.Id, partner.Name, partner.Idno, partner.ContactEmail, partner.ContactPhone),
            new ContractCustomer(customer.UserId, customer.FullName, customer.Email, customer.Phone, customer.DateOfBirth, customer.LicenseCategory, customer.LicenseIssuedOn),
            Vehicle(vehicle),
            new ContractPeriod(e.PickupAt, e.ReturnAt, Location(pickup), Location(dropOff)),
            e.Currency,
            e.PriceLines.Select(l => new ContractPriceLine(l.Kind, l.Description, l.Amount)).ToList(),
            e.Total,
            e.Extras.Select(x => new ContractExtra(x.Type, x.Quantity)).ToList(),
            e.Deposit,
            template.Body,
            template.CorporateClause,
            clock.TimeZone);

        var built = corporate is { IsActive: true }
            ? director.BuildCorporate(new RentalContractBuilder(), source, Corporate(corporate), clock.UtcNow)
            : director.BuildStandard(new RentalContractBuilder(), source, clock.UtcNow);
        if (built.IsFailure) return built.Error;

        repository.Add(built.Value);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;

        logger.LogInformation("Contract {Number} ({Kind}) generated for booking {BookingId}", built.Value.Number, built.Value.Kind, e.BookingId);
        return built.Value;
    }

    public static ContractVehicle Vehicle(FleetVehicleInfo v) =>
        new(v.VehicleId, v.Make, v.Model, v.RegistrationNumber, v.Class, v.FuelType, v.Transmission, v.Seats);

    private static ContractLocation Location(LocationInfo l) => new(l.Id, l.Name, $"{l.Address}, {l.City}");

    private static ContractCorporateClient Corporate(CorporateAccountInfo a) =>
        new(a.Id, a.CompanyName, a.Idno, a.BillingEmail, a.BillingAddress, a.FrameworkContractNumber, a.MonthlyBilling);

    private static InvalidOperationException Missing(string what, Guid id) => new($"Cannot generate the contract: {what} '{id}' not found.");
}
