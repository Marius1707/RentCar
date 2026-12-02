using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain;
using RentCar.Shared.Results;
using static RentCar.Tests.Inspections.InspectionTestData;

namespace RentCar.Tests.Inspections;

/// <summary>Completion of a return → damage cases → mechanic → operator → FinishRental → settled; full insurance; confirmation.</summary>
public sealed class DamageCaseFlowTests
{
    private static async Task<(InspectionsHarness H, Inspection Return)> ReturnWithNewDamageAsync(bool fullInsurance = false, int severity = 3)
    {
        var h = new InspectionsHarness(fullInsurance);
        h.CompletedPickup(p => Add(p, VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 2, "zgârietură veche"));
        var ret = h.DraftReturn();
        Ok(await h.Workflow.AddDamageAsync(ret.Id, new AddDamageRequest(VehicleZone.Left, VehicleComponent.Mirror, DamageType.Scratch, 2, "aceeași", null)));
        Ok(await h.Workflow.AddDamageAsync(ret.Id, new AddDamageRequest(VehicleZone.Front, VehicleComponent.Hood, DamageType.Dent, severity, "lovitură nouă", null)));
        Ok(await h.Workflow.RecordReadingsAsync(ret.Id, new ReadingsRequest(10_400, 90, true, null)));
        Ok(await h.Workflow.CompleteAsync(ret.Id));
        return (h, ret);
    }

    [Fact]
    public async Task Completing_a_return_marks_new_damages_and_opens_one_case_each_with_a_suggested_cost()
    {
        var (h, ret) = await ReturnWithNewDamageAsync();

        Assert.Equal(InspectionStatus.Completed, ret.Status);
        Assert.Equal(["lovitură nouă"], ret.NewDamages.Select(d => d.Description));
        var damageCase = Assert.Single(h.Repository.Cases);
        Assert.Equal(DamageCaseStatus.Open, damageCase.Status);
        Assert.Equal(1040m, damageCase.SuggestedCost); // Dent 800 × Hood 1.3 × severity 3 (1.0)
        Assert.Equal((BookingId, CustomerId), (damageCase.BookingId!.Value, damageCase.CustomerId!.Value));
        Assert.False(damageCase.CoveredByInsurance);
        Assert.False(ret.HasSevereDamage);
        var e = Assert.Single(ret.DomainEvents.OfType<VehicleInspectedIntegrationEvent>());
        Assert.Equal((10_400, 1, false), (e.Mileage, e.NewDamageCount, e.HasSevereDamage));
    }

    [Fact]
    public async Task A_severe_new_damage_takes_the_car_out_of_service()
    {
        var (_, ret) = await ReturnWithNewDamageAsync(severity: 4);

        Assert.True(ret.HasSevereDamage);
        Assert.True(Assert.Single(ret.DomainEvents.OfType<VehicleInspectedIntegrationEvent>()).HasSevereDamage);
    }

    [Fact]
    public async Task FinishRental_is_blocked_until_the_case_is_estimated_and_approved_then_gets_the_approved_charge()
    {
        var (h, ret) = await ReturnWithNewDamageAsync();
        var damageCase = h.Repository.Cases.Single();
        var condition = new VehicleCondition(0, 0, true, null);

        Assert.Equal("Inspections.DamageCasesPending", (await h.Service.PerformReturnInspectionAsync(BookingId, VehicleId, Guid.Empty, condition)).Error.Code);

        Ok(await h.Cases.EstimateAsync(damageCase.Id, new EstimateRequest(1200m, "Îndreptare + vopsire capotă")));
        Assert.Equal("Inspections.DamageCasesPending", (await h.Service.PerformReturnInspectionAsync(BookingId, VehicleId, Guid.Empty, condition)).Error.Code);

        Ok(await h.Cases.ApproveAsync(damageCase.Id, new ApproveRequest(null)));
        var report = Ok(await h.Service.PerformReturnInspectionAsync(BookingId, VehicleId, Guid.Empty, condition));

        Assert.Equal(ret.Id, report.InspectionId);
        Assert.Equal(10_400, report.Condition.Mileage); // the readings of the detailed inspection, not the facade's
        var finding = Assert.Single(report.NewDamages);
        Assert.Equal((1200m, damageCase.Id), (finding.EstimatedCost, finding.DamageCaseId!.Value));
        Assert.Equal(ret.CompletedAt, report.CompletedAt);
    }

    [Fact]
    public async Task Booking_closed_settles_the_approved_case_as_charged_once()
    {
        var (h, _) = await ReturnWithNewDamageAsync();
        var damageCase = h.Repository.Cases.Single();
        Ok(await h.Cases.EstimateAsync(damageCase.Id, new EstimateRequest(1200m, null)));
        Ok(await h.Cases.ApproveAsync(damageCase.Id, new ApproveRequest(1000m)));
        var handler = new BookingCompletedHandler(h.Repository, h.Clock, NullLogger<BookingCompletedHandler>.Instance);
        var completed = new BookingRentalCompletedIntegrationEvent(BookingId, VehicleId, 10_400, true, Now);

        await handler.HandleAsync(completed);
        await handler.HandleAsync(completed); // delivered again

        Assert.Equal(DamageCaseStatus.Charged, damageCase.Status);
        Assert.Equal((1000m, 1000m), (damageCase.ApprovedAmount!.Value, damageCase.ClientCharge));
    }

    [Fact]
    public async Task Full_insurance_cancels_the_client_charge_and_the_case_ends_waived()
    {
        var (h, _) = await ReturnWithNewDamageAsync(fullInsurance: true);
        var damageCase = h.Repository.Cases.Single();
        Assert.True(damageCase.CoveredByInsurance);

        Ok(await h.Cases.EstimateAsync(damageCase.Id, new EstimateRequest(1200m, null)));
        Ok(await h.Cases.ApproveAsync(damageCase.Id, new ApproveRequest(null)));
        var report = Ok(await h.Service.PerformReturnInspectionAsync(BookingId, VehicleId, Guid.Empty, new VehicleCondition(0, 0, true, null)));
        await new BookingCompletedHandler(h.Repository, h.Clock, NullLogger<BookingCompletedHandler>.Instance)
            .HandleAsync(new BookingRentalCompletedIntegrationEvent(BookingId, VehicleId, 10_400, true, Now));

        Assert.Equal(1200m, damageCase.ApprovedAmount);              // the company still knows the repair cost
        Assert.Equal(0m, Assert.Single(report.NewDamages).EstimatedCost); // the client pays nothing
        Assert.Equal(DamageCaseStatus.Waived, damageCase.Status);
        Assert.Contains("asigurarea extinsă", damageCase.WaiveReason);
    }

    [Fact]
    public void Case_transitions_follow_open_estimated_approved_then_charged_or_waived()
    {
        var ret = Return();
        var damage = Add(ret, VehicleZone.Front, VehicleComponent.Hood, DamageType.Dent, 3);
        var c = DamageCase.Open(ret, damage, 1040m, "MDL", coveredByInsurance: false, Now);

        Assert.Equal("Inspections.DamageCaseTransition", c.Approve(null, null, Now).Error.Code); // not estimated yet
        Assert.Equal("Inspections.InvalidAmount", c.Estimate(-1m, null, null, Now).Error.Code);
        Ok(c.Estimate(900m, null, null, Now));
        Ok(c.Estimate(950m, "revizuit", null, Now)); // the mechanic can revise
        Assert.False(c.IsDecided);
        Ok(c.Approve(null, null, Now));
        Assert.Equal((950m, 950m, true), (c.ApprovedAmount!.Value, c.ClientCharge, c.IsDecided));
        Assert.Equal("Inspections.DamageCaseTransition", c.Estimate(1m, null, null, Now).Error.Code);

        var waived = DamageCase.Open(ret, damage, 1040m, "MDL", false, Now);
        Ok(waived.Waive("Daună minoră, gest comercial", null, Now));
        Assert.Equal((DamageCaseStatus.Waived, 0m, true), (waived.Status, waived.ClientCharge, waived.IsDecided));
        Assert.Equal("Inspections.DamageCaseTransition", waived.Waive("din nou", null, Now).Error.Code);
    }

    [Fact]
    public async Task Facade_without_a_detailed_inspection_gets_a_quick_one_from_its_readings()
    {
        var h = new InspectionsHarness();

        var pickup = Ok(await h.Service.PerformPickupInspectionAsync(BookingId, VehicleId, new VehicleCondition(10_000, 95, true, null)));
        var ret = Ok(await h.Service.PerformReturnInspectionAsync(BookingId, VehicleId, pickup.InspectionId, new VehicleCondition(10_300, 80, true, null)));

        Assert.Equal(2, h.Repository.Inspections.Count);
        Assert.All(h.Repository.Inspections, i => Assert.Equal(InspectionStatus.Completed, i.Status));
        Assert.Equal(95, ((ReturnInspection)h.Repository.Inspections[1]).PickupFuelLevelPercent);
        Assert.Equal(pickup.InspectionId, ((ReturnInspection)h.Repository.Inspections[1]).PickupInspectionId);
        Assert.Empty(ret.NewDamages);
        Assert.Equal(10_300, ret.Condition.Mileage);
    }

    [Fact]
    public async Task A_second_inspection_of_the_same_kind_for_a_booking_is_refused()
    {
        var h = new InspectionsHarness();
        h.CompletedPickup();

        var again = await h.Workflow.CreateAsync(new CreateInspectionRequest(InspectionKind.Pickup, BookingId, null));

        Assert.Equal("Inspections.AlreadyExists", again.Error.Code);
    }

    [Fact]
    public async Task Damage_photos_go_to_file_storage_and_must_be_jpeg_or_png()
    {
        var h = new InspectionsHarness();
        var pickup = Ok(await h.Workflow.CreateAsync(new CreateInspectionRequest(InspectionKind.Pickup, BookingId, null)));
        var jpeg = Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10]);

        var added = Ok(await h.Workflow.AddDamageAsync(pickup.Id, new AddDamageRequest(VehicleZone.Rear, VehicleComponent.RearBumper, DamageType.Scratch, 1, "veche", [jpeg])));
        var bad = await h.Workflow.AddDamageAsync(pickup.Id, new AddDamageRequest(VehicleZone.Rear, VehicleComponent.RearBumper, DamageType.Scratch, 1, "x", [Convert.ToBase64String("GIF89a"u8.ToArray())]));

        Assert.Single(added.Damages.Single().Photos);
        await h.Files.Received(1).SaveAsync("inspections/photos", Arg.Any<string>(), "image/jpeg", Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
        Assert.Equal("Inspections.InvalidPhoto", bad.Error.Code);
    }

    // ---- Client confirmation (through the Contracts signing mechanism) ----

    [Fact]
    public async Task Client_confirms_the_completed_report_with_an_otp_on_its_content_hash()
    {
        var (h, ret) = await ReturnWithNewDamageAsync();
        h.Signing.SendOtpAsync(default!, default!, default).ReturnsForAnyArgs(new DocumentOtpSent(Guid.NewGuid(), NotificationChannel.Email, "i**@example.md", Now.AddMinutes(10), 3));
        h.Signing.SignWithOtpAsync(default!, default!, default, default!, default!).ReturnsForAnyArgs(c =>
            Result.Success(new DocumentSignatureInfo(Guid.NewGuid(), DocumentSignatureMethod.Otp, "Ion Popescu", c.Arg<DocumentToSign>().ContentHash, Now, "10.0.0.7", "Tablet", null, null)));

        Ok(await h.Confirmations.RequestOtpAsync(ret.Id, new ConfirmationOtpRequest()));
        var confirmed = Ok(await h.Confirmations.ConfirmWithOtpAsync(ret.Id, new ConfirmWithOtpRequest(Guid.NewGuid(), "123456"), h.Confirmations.Origin("10.0.0.7", "Tablet")));

        Assert.Equal(InspectionStatus.ConfirmedByClient, confirmed.Status);
        Assert.Equal(ret.ContentHash, confirmed.Confirmation!.ContentHash);
        await h.Signing.Received(1).SendOtpAsync(
            Arg.Is<DocumentToSign>(d => d.DocumentType == "InspectionReport" && d.DocumentId == ret.Id && d.ContentHash == ret.ContentHash && d.Title.StartsWith("INSP-")),
            Arg.Is<DocumentSigner>(s => s.UserId == CustomerId && s.Email == "ion@example.md"),
            NotificationChannel.Email, Arg.Any<CancellationToken>());
        Assert.Equal("Inspections.AlreadyConfirmed", (await h.Confirmations.RequestOtpAsync(ret.Id, new ConfirmationOtpRequest())).Error.Code);
    }

    [Fact]
    public async Task A_draft_or_maintenance_inspection_cannot_be_confirmed_by_a_client()
    {
        var h = new InspectionsHarness();
        var draft = Ok(await h.Workflow.CreateAsync(new CreateInspectionRequest(InspectionKind.Pickup, BookingId, null)));
        var maintenance = Ok(await h.Workflow.CreateAsync(new CreateInspectionRequest(InspectionKind.Maintenance, null, VehicleId, "Revizie")));

        Assert.Equal("Inspections.NotCompleted", (await h.Confirmations.RequestOtpAsync(draft.Id, new ConfirmationOtpRequest())).Error.Code);
        Assert.Equal("Inspections.NoClient", (await h.Confirmations.RequestOtpAsync(maintenance.Id, new ConfirmationOtpRequest())).Error.Code);
    }

    [Fact]
    public void A_confirmation_for_another_content_is_rejected()
    {
        var pickup = Completed(Pickup());

        var result = pickup.ConfirmByClient(new ClientConfirmation(Guid.NewGuid(), DocumentSignatureMethod.Otp, "Ion", Now, "other-hash", null, null));

        Assert.Equal("Inspections.ContentChanged", result.Error.Code);
    }
}
