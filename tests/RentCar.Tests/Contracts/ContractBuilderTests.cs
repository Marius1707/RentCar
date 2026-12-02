using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Building;
using static RentCar.Tests.Contracts.ContractTestData;

namespace RentCar.Tests.Contracts;

/// <summary>BUILDER: contract (standard, B2B) and addendum, driven by the director's recipes.</summary>
public sealed class ContractBuilderTests
{
    [Fact]
    public void Standard_recipe_builds_a_draft_with_every_part_and_both_client_signatures_required()
    {
        var contract = Standard();

        Assert.Equal("CTR-2026-000001", contract.Number);
        Assert.Equal(ContractKind.Standard, contract.Kind);
        Assert.Equal(RentalContractStatus.Draft, contract.Status);
        Assert.Equal(1, contract.CurrentVersion);
        Assert.Equal(BookingId, contract.BookingId);
        Assert.Equal(PartnerId, contract.PartnerId);
        Assert.Equal(CustomerId, contract.CustomerId);
        Assert.Equal(SignatureRequirement.ClientOtp | SignatureRequirement.ClientHandwritten, contract.RequiredSignatures);
        Assert.Equal(contract.RequiredSignatures, contract.MissingSignatures);

        var terms = contract.Terms;
        Assert.Equal("AutoRent SRL", terms.Company.Name);
        Assert.Equal("Ion Popescu", terms.Customer.FullName);
        Assert.Null(terms.Corporate);
        Assert.Equal("ABC 123", terms.Vehicle.RegistrationNumber);
        Assert.Equal(PickupAt, terms.Period.PickupAt);
        Assert.Equal(2, terms.PriceLines.Count);
        Assert.Equal(1350m, terms.Total);
        Assert.Equal(1000m, terms.Deposit);
        Assert.Equal(ExtraType.Gps, Assert.Single(terms.Extras).Type);
        Assert.Equal(ContractContentHasher.HashContract(contract.Number, 1, terms), contract.ContentHash);
    }

    [Fact]
    public void Conditions_are_the_company_template_with_the_placeholders_filled_in_local_time()
    {
        var conditions = Standard().Terms.Conditions;

        Assert.DoesNotContain("{{", conditions);
        Assert.Contains("AutoRent SRL (IDNO 1003600012345)", conditions);
        Assert.Contains("Ion Popescu", conditions);
        Assert.Contains("Skoda Octavia, nr. de înmatriculare ABC 123", conditions);
        Assert.Contains("01.12.2026 10:00", conditions);   // 08:00 UTC = 10:00 in Chisinau
        Assert.Contains("1.350,00 MDL", conditions);        // ro-MD formatting
        Assert.DoesNotContain("contractului-cadru", conditions); // B2B clause only for corporate clients
    }

    [Fact]
    public void Corporate_recipe_adds_the_corporate_client_and_the_framework_contract_clause()
    {
        var contract = CorporateContract();

        Assert.Equal(ContractKind.Corporate, contract.Kind);
        Assert.Equal("Moldsoft SA", contract.Terms.Corporate!.CompanyName);
        Assert.Contains("contractului-cadru nr. FC-2026-007", contract.Terms.Conditions);
        Assert.Contains("Moldsoft SA (IDNO 1009600099999)", contract.Terms.Conditions);
        Assert.Equal(SignatureRequirement.ClientOtp | SignatureRequirement.ClientHandwritten, contract.RequiredSignatures);
    }

    [Fact]
    public void Build_reports_every_missing_step()
    {
        var result = new RentalContractBuilder()
            .ForBooking(BookingId, Now)
            .WithNumber("CTR-2026-000009", 2026, 9)
            .WithParties(Company, Customer)
            .Build(Now);

        Assert.Equal("Contracts.Incomplete", result.Error.Code);
        var missing = result.Error.Details!["missing"];
        Assert.Contains("vehicle", missing);
        Assert.Contains("period", missing);
        Assert.Contains("price", missing);
        Assert.Contains("deposit", missing);
        Assert.Contains("conditions", missing);
        Assert.Contains("signatures", missing);
        Assert.DoesNotContain("parties", missing);
    }

    [Fact]
    public void A_return_before_the_pickup_is_rejected()
    {
        var source = Source() with { Period = new ContractPeriod(ReturnAt, PickupAt, Location, Location) };

        var result = new ContractDirector().BuildStandard(new RentalContractBuilder(), source, Now);

        Assert.Contains("period (return after pickup)", result.Error.Details!["missing"]);
    }

    [Fact]
    public void Builder_can_be_reset_and_reused()
    {
        var builder = new RentalContractBuilder();
        var director = new ContractDirector();

        var b2b = Ok(director.BuildCorporate(builder, Source("CTR-2026-000001", 1), Corporate, Now));
        var standard = Ok(director.BuildStandard(builder, Source("CTR-2026-000002", 2), Now));

        Assert.Equal(ContractKind.Corporate, b2b.Kind);
        Assert.Equal(ContractKind.Standard, standard.Kind); // nothing left over from the previous build
        Assert.Null(standard.Terms.Corporate);
        Assert.Equal(2, standard.Sequence);
    }

    [Fact]
    public void Extension_addendum_appends_the_price_moves_the_return_and_lists_the_changes()
    {
        var contract = Standard();

        var prepared = Extension(contract);

        var addendum = prepared.Addendum;
        Assert.Equal("CTR-2026-000001-A01", addendum.Number);
        Assert.Equal(AddendumKind.Extension, addendum.Kind);
        Assert.Equal(1, addendum.FromVersion);
        Assert.Equal(2, addendum.ToVersion);
        Assert.Equal(400m, addendum.PriceChange);
        Assert.Equal(SignatureRequirement.ClientOtp, addendum.RequiredSignatures);
        Assert.Contains("prelungirea", addendum.Title);
        Assert.Contains(addendum.Changes, c => c.Field == "Period.ReturnAt");
        Assert.Contains(addendum.Changes, c => c is { Field: "Total", Before: "1350.00", After: "1750.00" });
        Assert.Contains(addendum.Changes, c => c is { Field: "PriceLines", Before: null } && c.After!.Contains("Prelungire"));

        Assert.Equal(ReturnAt.AddDays(1), prepared.NewTerms.Period.ReturnAt);
        Assert.Equal(3, prepared.NewTerms.PriceLines.Count);
        Assert.Equal(ReturnAt, contract.Terms.Period.ReturnAt); // building does not touch the contract
        Assert.Equal(1, contract.CurrentVersion);
    }

    [Fact]
    public void Undoing_an_extension_is_an_extension_cancelled_addendum()
    {
        var contract = Standard();
        var prepared = Ok(new ContractDirector().BuildReturnChangeAddendum(
            new AddendumBuilder(), contract, ReturnAt.AddDays(-1), -400m, [new ContractPriceLine("ExtensionCancelled", "Anulare prelungire", -400m)], 950m,
            "return:2", Chisinau, Now));

        Assert.Equal(AddendumKind.ExtensionCancelled, prepared.Addendum.Kind);
        Assert.Equal(-400m, prepared.Addendum.PriceChange);
    }

    [Fact]
    public void Vehicle_change_addendum_replaces_the_vehicle_only()
    {
        var contract = Standard();

        var prepared = Ok(new ContractDirector().BuildVehicleChangeAddendum(new AddendumBuilder(), contract, OtherVehicle, "vehicle:1", Chisinau, Now));

        Assert.Equal(AddendumKind.VehicleChange, prepared.Addendum.Kind);
        var change = Assert.Single(prepared.Addendum.Changes, c => c.Field == "Vehicle");
        Assert.Equal("Skoda Octavia (ABC 123)", change.Before);
        Assert.Equal("VW Golf (XYZ 789)", change.After);
        Assert.DoesNotContain(prepared.Addendum.Changes, c => c.Field.StartsWith("Period"));
        Assert.Equal(contract.Terms.Total, prepared.NewTerms.Total);
    }

    [Fact]
    public void An_addendum_that_changes_nothing_is_rejected()
    {
        var contract = Standard();

        var result = new ContractDirector().BuildVehicleChangeAddendum(new AddendumBuilder(), contract, Vehicle, "vehicle:1", Chisinau, Now);

        Assert.Equal("Contracts.NothingChanged", result.Error.Code);
    }

    [Fact]
    public void Addendum_without_a_source_is_incomplete()
    {
        var result = new AddendumBuilder().For(Standard()).ChangeVehicle(OtherVehicle).Build(Now);

        Assert.Contains("source", result.Error.Details!["missing"]);
    }

    [Fact]
    public void Addenda_are_numbered_in_sequence()
    {
        var contract = Standard();
        Ok(contract.Amend(Extension(contract, "return:1"), Now));

        var second = Extension(contract, "return:2");

        Assert.Equal("CTR-2026-000001-A02", second.Addendum.Number);
        Assert.Equal(2, second.Addendum.FromVersion);
        Assert.Equal(3, second.Addendum.ToVersion);
    }

    [Fact]
    public void Numbers_are_per_company_and_year()
    {
        var sequence = new ContractSequence(PartnerId, 2026);

        Assert.Equal("CTR-2026-000001", sequence.Next().Number);
        Assert.Equal(("CTR-2026-000002", 2), sequence.Next());
        Assert.Equal("CTR-2027-000001", new ContractSequence(PartnerId, 2027).Next().Number);
    }
}
