using RentCar.Modules.Contracts.Domain;
using RentCar.Modules.Contracts.Domain.Versioning;
using static RentCar.Tests.Contracts.ContractTestData;

namespace RentCar.Tests.Contracts;

/// <summary>MEMENTO: snapshots of every version (originator = contract, caretaker = history) and comparison.</summary>
public sealed class ContractMementoTests
{
    [Fact]
    public void Memento_keeps_the_version_it_was_taken_from_after_the_contract_changes()
    {
        var contract = Standard();
        var before = contract.Terms;
        var hashBefore = contract.ContentHash;

        var memento = contract.CreateMemento("Prelungire", Now);
        Ok(contract.Amend(Extension(contract), Now));

        Assert.Equal(1, memento.Version);
        Assert.Same(before, memento.Terms);
        Assert.Equal(hashBefore, memento.ContentHash);
        Assert.Equal(ReturnAt, memento.Terms.Period.ReturnAt);
        Assert.Equal(2, contract.CurrentVersion);
        Assert.Equal(ReturnAt.AddDays(1), contract.Terms.Period.ReturnAt);
        Assert.NotEqual(hashBefore, contract.ContentHash);
    }

    [Fact]
    public void Memento_exposes_no_way_to_change_it()
    {
        var writable = typeof(ContractMemento).GetProperties().Where(p => p.SetMethod is { IsPublic: true }).Select(p => p.Name);
        var mutators = typeof(ContractMemento).GetMethods().Where(m => m.DeclaringType == typeof(ContractMemento) && !m.IsSpecialName);

        Assert.Empty(writable);
        Assert.Empty(mutators);
        Assert.Empty(typeof(ContractMemento).GetConstructors()); // only the originator (same assembly) creates it
    }

    [Fact]
    public void History_keeps_the_versions_in_order_and_refuses_duplicates()
    {
        var contract = Standard();
        var history = new ContractHistory(contract.Id, []);

        Ok(history.Save(contract.CreateMemento("v1", Now)));
        Ok(contract.Amend(Extension(contract, "return:1"), Now));
        Ok(history.Save(contract.CreateMemento("v2", Now)));

        Assert.Equal([1, 2], history.Versions.Select(v => v.Version));
        Assert.Equal(2, history.Added.Count);
        Assert.Equal("v1", history.Get(1)!.Reason);
        Assert.Null(history.Get(5));
        Assert.Equal("Contracts.HistoryOutOfOrder", history.Save(contract.CreateMemento("again", Now)).Error.Code); // v2 again
    }

    [Fact]
    public void History_ignores_snapshots_of_other_contracts()
    {
        var a = Standard();
        var b = Standard();

        var history = new ContractHistory(a.Id, [a.CreateMemento("a", Now), b.CreateMemento("b", Now)]);

        Assert.Single(history.Versions);
        Assert.Equal("Contracts.NotFound", history.Save(b.CreateMemento("b", Now)).Error.Code);
    }

    [Fact]
    public void Comparing_two_versions_lists_the_changed_fields_only()
    {
        var contract = Standard();
        var v1 = contract.CreateMemento("v1", Now);
        Ok(contract.Amend(Extension(contract), Now));

        var differences = ContractComparer.Compare(v1.Terms, contract.Terms);

        Assert.Equal(["Period.ReturnAt", "Total", "PriceLines"], differences.Select(d => d.Field));
        Assert.Equal("2026-12-04 08:00 UTC", differences[0].Before);
        Assert.Equal("2026-12-05 08:00 UTC", differences[0].After);
        Assert.Empty(ContractComparer.Compare(contract.Terms, contract.Terms));
    }

    [Fact]
    public async Task Extension_event_saves_a_snapshot_then_adds_an_addendum_once()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());
        var e = new BookingExtendedIntegrationEvent(BookingId, ReturnAt, ReturnAt.AddDays(1), 400m, 1750m, "MDL",
            [new BookingLine("Base", "Prelungire: 1 zi × 400.00", 400m)], IsReverted: false, Now);

        Ok(await h.Amendments.ApplyReturnChangeAsync(e));
        Ok(await h.Amendments.ApplyReturnChangeAsync(e)); // delivered again by the outbox

        var memento = Assert.Single(h.Repository.Versions);
        Assert.Equal(1, memento.Version);
        Assert.Equal(ReturnAt, memento.Terms.Period.ReturnAt);
        Assert.StartsWith("Prelungire până la 05.12.2026 10:00", memento.Reason); // local time
        Assert.Equal(2, contract.CurrentVersion);
        Assert.Equal(1750m, contract.Terms.Total);
        Assert.Single(contract.Addenda);
    }

    [Fact]
    public async Task Every_version_is_listed_and_any_one_can_be_compared_with_the_current_one()
    {
        var h = new ContractsHarness();
        var contract = h.Store(Standard());
        Ok(await h.Amendments.ApplyReturnChangeAsync(new BookingExtendedIntegrationEvent(BookingId, ReturnAt, ReturnAt.AddDays(1), 400m, 1750m, "MDL",
            [new BookingLine("Base", "Prelungire", 400m)], false, Now)));
        Ok(await h.Amendments.ApplyVehicleChangeAsync(new BookingVehicleChangedIntegrationEvent(BookingId, VehicleId, OtherVehicle.VehicleId, Now.AddMinutes(5))));

        var versions = Ok(await h.Service.ListVersionsAsync(contract.Id));
        Assert.Equal([1, 2, 3], versions.Select(v => v.Version));
        Assert.True(versions[^1].IsCurrent);
        Assert.All(versions.Take(2), v => Assert.False(v.IsCurrent));

        var fromFirst = Ok(await h.Service.CompareAsync(contract.Id, 1, null));
        Assert.Equal((1, 3), (fromFirst.FromVersion, fromFirst.ToVersion));
        Assert.Contains(fromFirst.Differences, d => d.Field == "Vehicle");
        Assert.Contains(fromFirst.Differences, d => d.Field == "Period.ReturnAt");

        var lastStep = Ok(await h.Service.CompareAsync(contract.Id, 2, 3));
        Assert.Contains(lastStep.Differences, d => d.Field == "Vehicle");
        Assert.DoesNotContain(lastStep.Differences, d => d.Field == "Period.ReturnAt");

        var v1 = Ok(await h.Service.GetVersionAsync(contract.Id, 1));
        Assert.Equal("ABC 123", v1.Terms.Vehicle.RegistrationNumber);
        Assert.Equal("Contracts.VersionNotFound", (await h.Service.CompareAsync(contract.Id, 9, null)).Error.Code);
    }

    [Fact]
    public async Task A_change_before_the_booking_has_a_contract_needs_no_addendum()
    {
        var h = new ContractsHarness();

        Ok(await h.Amendments.ApplyVehicleChangeAsync(new BookingVehicleChangedIntegrationEvent(BookingId, VehicleId, OtherVehicle.VehicleId, Now)));

        Assert.Empty(h.Repository.Versions);
    }

    [Fact]
    public void A_change_before_signing_is_signed_with_the_contract_one_after_signing_needs_its_own_signature()
    {
        var unsigned = Standard();
        Ok(unsigned.Amend(Extension(unsigned), Now));
        Assert.Equal(AddendumStatus.NoSignatureRequired, Assert.Single(unsigned.Addenda).Status);
        Assert.False(unsigned.HasUnsignedAddenda);

        var signed = SignedContract();
        Ok(signed.Amend(Extension(signed), Now));
        Assert.Equal(AddendumStatus.PendingSignature, Assert.Single(signed.Addenda).Status);
        Assert.True(signed.HasUnsignedAddenda);
        Assert.False(signed.ToSummary().IsReadyForHandover);
    }

    [Fact]
    public void A_closed_contract_cannot_be_amended()
    {
        var contract = SignedContract();
        Ok(contract.Activate(Now));
        Ok(contract.Close(Now));

        Assert.Equal("Contracts.InvalidStatus", contract.Amend(Extension(contract), Now).Error.Code);
    }

    internal static RentalContract SignedContract()
    {
        var contract = Standard();
        Ok(contract.AddSignature(ContractSignature.ByOtp(contract, null, Guid.NewGuid(), null, Now, "10.0.0.1", null), Now));
        Ok(contract.AddSignature(ContractSignature.Handwritten(contract, "k.png", "ab", null, Now, "10.0.0.1", null), Now));
        Assert.Equal(RentalContractStatus.Signed, contract.Status);
        return contract;
    }
}
