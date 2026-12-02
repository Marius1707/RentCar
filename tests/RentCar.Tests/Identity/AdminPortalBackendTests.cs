using Microsoft.Extensions.Options;
using NSubstitute;
using RentCar.Modules.Bookings.Application;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Admin;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Contracts;
using RentCar.Shared.Events;
using RentCar.Shared.Outbox;
using RentCar.Shared.Results;

namespace RentCar.Tests.Identity;

/// <summary>Backend added for the platform Admin (frontend step 4): user administration, audit journals, consents, outbox retry.</summary>
public sealed class AdminPortalBackendTests
{
    private readonly SecurityHarness _h = new();
    private readonly InMemoryIdentityAdminRepository _admin;

    public AdminPortalBackendTests() => _admin = new InMemoryIdentityAdminRepository(_h.Users);

    private IdentityAdminService Service(User actor) =>
        new(_h.Users, _admin, new TestCurrentUser(actor.Role, actor.PartnerId, actor.Id), Options.Create(_h.Privacy), _h.Clock, new UserListQueryValidator(), new AdminReasonRequestValidator());

    private Task<Result<LoginResponse>> Login(string email) => _h.Auth.LoginAsync(new LoginRequest(email, SecurityHarness.Password));

    [Fact]
    public async Task Resetting_2fa_removes_it_ends_the_sessions_and_an_operator_must_set_it_up_again()
    {
        var admin = _h.AddStaff("admin@rentcar.md", UserRole.Admin);
        var op = _h.AddStaff("op@rentcar.md", UserRole.Operator);
        var account = _h.Account(op);
        var setup = (await account.BeginTwoFactorSetupAsync()).Value;
        Assert.True((await account.EnableTwoFactorAsync(new TwoFactorCodeRequest(_h.Code(setup.Secret)))).IsSuccess);
        op.IssueRefreshToken("hash", _h.Clock.GetUtcNow().UtcDateTime.AddDays(7), _h.Clock.GetUtcNow().UtcDateTime);
        Assert.True((await Login("op@rentcar.md")).Value.TwoFactorRequired);

        Assert.Equal("Validation", (await Service(admin).ResetTwoFactorAsync(op.Id, new AdminReasonRequest(""))).Error.Code);
        var reset = await Service(admin).ResetTwoFactorAsync(op.Id, new AdminReasonRequest("Telefon pierdut"));

        Assert.False(reset.Value.TwoFactorEnabled);
        Assert.Equal("Identity.Admin.TwoFactorNotEnabled", (await Service(admin).ResetTwoFactorAsync(op.Id, new AdminReasonRequest("din nou"))).Error.Code);
        Assert.All(op.RefreshTokens, t => Assert.NotNull(t.RevokedAt));
        Assert.True((await Login("op@rentcar.md")).Value.TwoFactorSetupRequired); // the role requires 2FA: set it up again
        Assert.Equal("Identity.Admin.NotYourself", (await Service(admin).ResetTwoFactorAsync(admin.Id, new AdminReasonRequest("eu"))).Error.Code);
    }

    [Fact]
    public async Task A_deactivated_account_cannot_sign_in_until_reactivated_and_an_admin_cannot_deactivate_itself()
    {
        var admin = _h.AddStaff("admin@rentcar.md", UserRole.Admin);
        var mechanic = _h.AddStaff("mec@rentcar.md", UserRole.Mechanic);
        Assert.True((await Login("mec@rentcar.md")).IsSuccess);

        Assert.False((await Service(admin).DeactivateAsync(mechanic.Id, new AdminReasonRequest("A plecat din firmă"))).Value.IsActive);
        Assert.Equal("Identity.InvalidCredentials", (await Login("mec@rentcar.md")).Error.Code);
        Assert.Equal("Identity.Admin.AlreadyInactive", (await Service(admin).DeactivateAsync(mechanic.Id, new AdminReasonRequest("x"))).Error.Code);
        Assert.Equal("Identity.Admin.NotYourself", (await Service(admin).DeactivateAsync(admin.Id, new AdminReasonRequest("x"))).Error.Code);

        Assert.True((await Service(admin).ActivateAsync(mechanic.Id)).Value.IsActive);
        Assert.True((await Login("mec@rentcar.md")).IsSuccess);
    }

    [Fact]
    public async Task Unlock_ends_a_lockout_after_failed_sign_ins()
    {
        var admin = _h.AddStaff("admin@rentcar.md", UserRole.Admin);
        var mechanic = _h.AddStaff("mec@rentcar.md", UserRole.Mechanic);
        for (var i = 0; i < 5; i++) await _h.Auth.LoginAsync(new LoginRequest("mec@rentcar.md", "Wrong!Pass#1"));
        Assert.Equal("Identity.LockedOut", (await Login("mec@rentcar.md")).Error.Code);
        Assert.Equal(mechanic.Id, Assert.Single((await Service(admin).ListUsersAsync(new UserListQuery { LockedOut = true })).Value.Items).Id);

        var unlocked = (await Service(admin).UnlockAsync(mechanic.Id)).Value;

        Assert.Equal((0, (DateTime?)null), (unlocked.FailedSignIns, unlocked.LockoutEndUtc));
        Assert.True((await Login("mec@rentcar.md")).IsSuccess);
    }

    [Fact]
    public async Task The_user_list_filters_by_role_company_state_and_text_and_is_admin_only()
    {
        var admin = _h.AddStaff("admin@rentcar.md", UserRole.Admin);
        var partner = Guid.NewGuid();
        var op = _h.AddStaff("ana.op@rentcar.md", UserRole.Operator, partner);
        _h.AddStaff("mec@rentcar.md", UserRole.Mechanic, partner);
        _h.AddStaff("other.op@rentcar.md", UserRole.Operator);

        Assert.Equal(2, (await Service(admin).ListUsersAsync(new UserListQuery { PartnerId = partner })).Value.TotalCount);
        Assert.Equal(2, (await Service(admin).ListUsersAsync(new UserListQuery { Role = UserRole.Operator })).Value.TotalCount);
        Assert.Equal(op.Id, Assert.Single((await Service(admin).ListUsersAsync(new UserListQuery { Text = "ana" })).Value.Items).Id);
        Assert.Equal("Identity.Forbidden", (await Service(op).ListUsersAsync(new UserListQuery())).Error.Code);
        Assert.Equal("Identity.Forbidden", (await Service(op).UnlockAsync(admin.Id)).Error.Code);
    }

    [Fact]
    public async Task The_consent_overview_counts_the_latest_decision_of_each_user_against_the_current_versions()
    {
        var admin = _h.AddStaff("admin@rentcar.md", UserRole.Admin);
        await _h.Auth.RegisterClientAsync(SecurityHarness.Client("a@example.md", marketing: true));
        await _h.Auth.RegisterClientAsync(SecurityHarness.Client("b@example.md"));
        var old = _h.Users.Users.Single(u => u.Email == "b@example.md");
        old.RecordConsent(ConsentType.Terms, "2025-01", true, _h.Clock.GetUtcNow().UtcDateTime.AddDays(1), null); // a later decision on an old text

        var overview = (await Service(admin).GetConsentsAsync()).Value;

        var terms = overview.Consents.Single(c => c.Type == ConsentType.Terms);
        Assert.Equal((_h.Privacy.TermsVersion, true, 1, 1), (terms.CurrentVersion, terms.Required, terms.GrantedCurrent, terms.GrantedOlder));
        var marketing = overview.Consents.Single(c => c.Type == ConsentType.Marketing);
        Assert.Equal((false, 1), (marketing.Required, marketing.GrantedCurrent));
    }

    [Fact]
    public async Task The_admin_audit_journal_resolves_the_actor_and_filters_failures()
    {
        var admin = _h.AddStaff("admin@rentcar.md", UserRole.Admin);
        var now = _h.Clock.GetUtcNow().UtcDateTime;
        _admin.Add(AdminAuditEntry.Record(admin.Id, "Users.ResetTwoFactor", "POST", "/api/identity/users/x/two-factor/reset", 200, "{\"reason\":\"telefon\"}", "c1", now));
        _admin.Add(AdminAuditEntry.Record(admin.Id, "Partners.Suspend", "POST", "/api/partners/y/suspend", 409, null, "c2", now.AddMinutes(1)));

        var all = (await Service(admin).ListAuditAsync(new AdminAuditQuery())).Value;
        var failed = (await Service(admin).ListAuditAsync(new AdminAuditQuery { Succeeded = false })).Value;

        Assert.Equal(["Partners.Suspend", "Users.ResetTwoFactor"], all.Items.Select(e => e.Action));
        Assert.All(all.Items, e => Assert.Equal("admin@rentcar.md", e.ActorEmail));
        Assert.Equal("Partners.Suspend", Assert.Single(failed.Items).Action);
    }

    [Fact]
    public void The_audit_filter_keeps_the_arguments_but_masks_secrets()
    {
        var details = AdminAuditFilter.Describe(new Dictionary<string, object?>
        {
            ["userId"] = Guid.Empty,
            ["request"] = new
            {
                Email = "op@rentcar.md", Password = "Str0ng!Pass#1", Reason = "telefon împrumutat", ImageBase64 = "AAAA", Code = "123456", PromoCode = "VARA",
                Tasks = new[] { new { Code = "OIL", Name = "Schimb ulei" } }
            },
            ["ct"] = CancellationToken.None
        })!;

        Assert.Contains("\"reason\":\"telefon împrumutat\"", details); // readable diacritics, not escaped
        Assert.Contains("\"code\":\"OIL\"", details); // a nested code (a plan task) is data, not a secret
        Assert.Contains("\"promoCode\":\"VARA\"", details);
        Assert.DoesNotContain("Str0ng", details);
        Assert.DoesNotContain("123456", details);
        Assert.DoesNotContain("AAAA", details);
        Assert.Null(AdminAuditFilter.Describe(new Dictionary<string, object?> { ["ct"] = CancellationToken.None }));
    }

    private sealed record TestEvent(Guid Id) : IIntegrationEvent
    {
        public DateTime OccurredOnUtc { get; init; } = DateTime.UtcNow;
    }

    [Fact]
    public void A_dead_lettered_outbox_message_is_put_back_in_the_queue_by_a_manual_retry()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var message = OutboxMessage.From(new TestEvent(Guid.NewGuid()), now);
        for (var i = 0; i < 3; i++) message.MarkFailed("handler down", now, maxAttempts: 3, TimeSpan.FromMinutes(5));
        Assert.True(message.IsDeadLettered);

        Assert.True(message.Requeue(now.AddHours(1)));

        Assert.Equal((false, 0, now.AddHours(1)), (message.IsDeadLettered, message.Attempts, message.NextAttemptAtUtc));
        message.MarkProcessed(now.AddHours(1));
        Assert.False(message.Requeue(now.AddHours(2))); // delivered: nothing to retry
    }

    [Fact]
    public async Task The_global_booking_audit_is_scoped_to_the_operators_company_and_open_to_the_admin()
    {
        var inner = Substitute.For<IBookingOperatorService>();
        inner.SearchAuditAsync(default!).ReturnsForAnyArgs(Result.Success(new PagedResult<GlobalAuditEntryDto>([], 1, 50, 0)));
        var own = Guid.NewGuid();
        var other = Guid.NewGuid();

        await new TenantBookingOperatorServiceProxy(inner, TestCurrentUser.Operator(own)).SearchAuditAsync(new AuditSearchQuery { PartnerId = other });
        await new TenantBookingOperatorServiceProxy(inner, TestCurrentUser.Admin()).SearchAuditAsync(new AuditSearchQuery { PartnerId = other });

        await inner.Received(1).SearchAuditAsync(Arg.Is<AuditSearchQuery>(q => q.PartnerId == own), Arg.Any<CancellationToken>());
        await inner.Received(1).SearchAuditAsync(Arg.Is<AuditSearchQuery>(q => q.PartnerId == other), Arg.Any<CancellationToken>());
        Assert.Equal("Booking.Forbidden", (await new TenantBookingOperatorServiceProxy(inner, TestCurrentUser.Client()).SearchAuditAsync(new AuditSearchQuery())).Error.Code);
    }
}
