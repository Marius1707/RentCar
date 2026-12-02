using NSubstitute;
using RentCar.Modules.Inspections.Application;
using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Inspections.Domain.Tree;
using RentCar.Modules.Inspections.Infrastructure;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using static RentCar.Tests.Inspections.InspectionTestData;

namespace RentCar.Tests.Inspections;

public sealed class InspectionProxyAndPdfTests
{
    private static readonly Guid InspectionId = Guid.NewGuid();
    private static readonly Guid CaseId = Guid.NewGuid();

    private static (TenantInspectionApiProxy Proxy, IInspectionApi Inner) Proxy(TestCurrentUser user)
    {
        var inner = Substitute.For<IInspectionApi>();
        inner.GetOwnerAsync(InspectionId, Arg.Any<CancellationToken>()).Returns(new InspectionOwner(InspectionId, PartnerId, CustomerId));
        inner.GetCasePartnerAsync(CaseId, Arg.Any<CancellationToken>()).Returns(PartnerId);
        inner.GetAsync(default).ReturnsForAnyArgs(Result.Success<InspectionDto>(null!));
        inner.CompleteAsync(default).ReturnsForAnyArgs(Result.Success<InspectionDto>(null!));
        inner.EstimateCaseAsync(default, default!).ReturnsForAnyArgs(Result.Success<DamageCaseDto>(null!));
        inner.ApproveCaseAsync(default, default!).ReturnsForAnyArgs(Result.Success<DamageCaseDto>(null!));
        return (new TenantInspectionApiProxy(inner, user), inner);
    }

    [Fact]
    public async Task Staff_of_another_company_get_404_and_the_client_only_reads_its_own()
    {
        Assert.True((await Proxy(TestCurrentUser.Mechanic(PartnerId)).Proxy.CompleteAsync(InspectionId)).IsSuccess);
        Assert.Equal("Inspections.NotFound", (await Proxy(TestCurrentUser.Operator(Guid.NewGuid())).Proxy.GetAsync(InspectionId)).Error.Code);
        Assert.True((await Proxy(new TestCurrentUser(UserRole.Client, UserId: CustomerId)).Proxy.GetAsync(InspectionId)).IsSuccess);
        Assert.Equal("Inspections.NotFound", (await Proxy(new TestCurrentUser(UserRole.Client, UserId: Guid.NewGuid())).Proxy.GetAsync(InspectionId)).Error.Code);
        Assert.Equal("Inspections.Forbidden", (await Proxy(new TestCurrentUser(UserRole.Client, UserId: CustomerId)).Proxy.CompleteAsync(InspectionId)).Error.Code);
    }

    [Fact]
    public async Task Mechanics_estimate_and_operators_approve()
    {
        Assert.True((await Proxy(TestCurrentUser.Mechanic(PartnerId)).Proxy.EstimateCaseAsync(CaseId, new EstimateRequest(100, null))).IsSuccess);
        Assert.Equal("Inspections.Forbidden", (await Proxy(TestCurrentUser.Operator(PartnerId)).Proxy.EstimateCaseAsync(CaseId, new EstimateRequest(100, null))).Error.Code);
        Assert.True((await Proxy(TestCurrentUser.Operator(PartnerId)).Proxy.ApproveCaseAsync(CaseId, new ApproveRequest(null))).IsSuccess);
        Assert.Equal("Inspections.Forbidden", (await Proxy(TestCurrentUser.Mechanic(PartnerId)).Proxy.ApproveCaseAsync(CaseId, new ApproveRequest(null))).Error.Code);
        Assert.Equal("Inspections.DamageCaseNotFound", (await Proxy(TestCurrentUser.Operator(Guid.NewGuid())).Proxy.ApproveCaseAsync(CaseId, new ApproveRequest(null))).Error.Code);
    }

    [Fact]
    public void Pdf_report_is_rendered_from_the_report_visitor_data()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var ret = Return();
        var dent = Add(ret, VehicleZone.Front, VehicleComponent.Hood, DamageType.Dent, 3, "lovitură");
        Completed(ret, mileage: 10_300, fuel: 70, newIds: new HashSet<Guid> { dent.Id });
        var visitor = new InspectionReportVisitor();
        ret.Tree().Accept(visitor);
        var damageCase = DamageCase.Open(ret, dent, 1040m, "MDL", false, Now);

        var pdf = new QuestPdfInspectionRenderer().Render(new InspectionPdfModel(ret, visitor.Result(), [damageCase], "AutoRent SRL", "Skoda Octavia (ABC 123)", null, Chisinau));

        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
    }

    private static readonly TimeZoneInfo Chisinau = TimeZoneInfo.FindSystemTimeZoneById("Europe/Chisinau");
}
