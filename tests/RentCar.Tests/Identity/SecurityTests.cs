using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Modules.Identity.Infrastructure.Security;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Security;

namespace RentCar.Tests.Identity;

public sealed class TotpTests
{
    // RFC 6238, appendix B (SHA-1 seed "12345678901234567890"); the last 6 of the 8 published digits.
    private static readonly string RfcSecret = Totp.Base32Encode("12345678901234567890"u8);

    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    public void Codes_match_the_rfc_6238_test_vectors(long unixSeconds, string expected) =>
        Assert.Equal(expected, Totp.Code(RfcSecret, unixSeconds / Totp.PeriodSeconds));

    [Fact]
    public void A_code_is_accepted_one_step_around_now_and_the_step_is_returned()
    {
        var now = new DateTime(2026, 11, 30, 10, 0, 15, DateTimeKind.Utc);
        var step = Totp.TimeStep(now);

        Assert.Equal(step, Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step), now));
        Assert.Equal(step - 1, Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 1), now));      // clock drift
        Assert.Null(Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 3), now));
        Assert.Null(Totp.Verify(RfcSecret, "12a456", now));
        Assert.Null(Totp.Verify(RfcSecret, null, now));
    }

    [Fact]
    public void Secrets_are_160_bit_base32_and_the_uri_is_the_google_authenticator_format()
    {
        var secret = Totp.GenerateSecret();

        Assert.Equal(32, secret.Length);
        Assert.Equal(20, Totp.Base32Decode(secret).Length);
        Assert.Equal(secret, Totp.Base32Encode(Totp.Base32Decode(secret)));
        Assert.Equal($"otpauth://totp/RentCar:ana%40x.md?secret={secret}&issuer=RentCar&algorithm=SHA1&digits=6&period=30",
            Totp.OtpAuthUri("RentCar", "ana@x.md", secret));
    }
}

/// <summary>Identity wired for the security tests: real AuthService / AccountSecurityService, in-memory users, ephemeral Data Protection.</summary>
internal sealed class SecurityHarness
{
    public const string Password = "Str0ng!Pass#1";

    public SecurityHarness()
    {
        var security = Options.Create(Security);
        Auth = new AuthService(Users, Hasher, new JwtTokenService(Options.Create(new JwtOptions { SigningKey = new string('k', 48) }), Clock), Protector, new TestRequestOrigin(),
            security, Options.Create(Privacy), Clock, new RegisterClientRequestValidator(Clock), new LoginRequestValidator());
    }

    public IdentitySecurityOptions Security { get; } = new();
    public IdentityPrivacyOptions Privacy { get; } = new();
    public InMemoryUserRepository Users { get; } = new();
    public PasswordHasher<User> Hasher { get; } = new();
    public TestTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero));
    public DataProtectionTwoFactorProtector Protector { get; } = new(new EphemeralDataProtectionProvider());
    public AuthService Auth { get; }

    public AccountSecurityService Account(User user) =>
        new(Users, new TestCurrentUser(user.Role, user.PartnerId, user.Id), Hasher, Protector, Options.Create(Security), Clock, new ChangePasswordRequestValidator());

    public string Code(string secret, int stepOffset = 0) => Totp.Code(secret, Totp.TimeStep(Clock.GetUtcNow().UtcDateTime) + stepOffset);

    public User AddStaff(string email, UserRole role, Guid? partnerId = null)
    {
        var user = User.CreateStaff(email, "Staff", "User", role, partnerId ?? (role is UserRole.Operator or UserRole.Mechanic ? Guid.NewGuid() : null), Clock.GetUtcNow().UtcDateTime).Value;
        user.SetPasswordHash(Hasher.HashPassword(user, Password));
        Users.Add(user);
        return user;
    }

    public static RegisterClientRequest Client(string email, string password = Password, bool terms = true, bool data = true, bool marketing = false) =>
        new(email, password, "Ion", "Popescu", "+37369000000", $"2{Random.Shared.NextInt64(100000000000, 999999999999)}", new DateOnly(1990, 5, 10), "MD123456", "B",
            new DateOnly(2010, 6, 1), terms, data, marketing);
}

public sealed class TwoFactorAndLockoutTests
{
    private readonly SecurityHarness _h = new();

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Operator)]
    public async Task Admin_and_operator_must_set_up_2fa_before_receiving_tokens(UserRole role)
    {
        var user = _h.AddStaff("staff@rentcar.md", role);

        var login = await _h.Auth.LoginAsync(new LoginRequest("staff@rentcar.md", SecurityHarness.Password));

        Assert.True(login.Value.TwoFactorSetupRequired);
        Assert.Null(login.Value.AccessToken);
        Assert.StartsWith("otpauth://totp/RentCar:staff%40rentcar.md?secret=", login.Value.TwoFactorSetup!.OtpAuthUri);

        var done = await _h.Auth.CompleteTwoFactorSetupAsync(new TwoFactorLoginRequest(login.Value.TwoFactorToken!, _h.Code(login.Value.TwoFactorSetup.Secret)));

        Assert.NotNull(done.Value.AccessToken);
        Assert.Equal(8, done.Value.RecoveryCodes!.Count);
        Assert.True(user.TwoFactorEnabled);
        Assert.NotEqual(login.Value.TwoFactorSetup.Secret, user.TwoFactorSecret); // stored encrypted
    }

    [Theory]
    [InlineData(UserRole.Mechanic)]
    [InlineData(UserRole.Client)]
    public async Task Mechanics_and_clients_sign_in_without_2fa_by_default(UserRole role)
    {
        if (role == UserRole.Client) await _h.Auth.RegisterClientAsync(SecurityHarness.Client("ion@example.md"));
        else _h.AddStaff("ion@example.md", role);

        var login = await _h.Auth.LoginAsync(new LoginRequest("ion@example.md", SecurityHarness.Password));

        Assert.NotNull(login.Value.AccessToken);
        Assert.False(login.Value.TwoFactorRequired || login.Value.TwoFactorSetupRequired);
    }

    private async Task<(User User, string Secret, IReadOnlyList<string> RecoveryCodes)> AdminWith2FaAsync()
    {
        var user = _h.AddStaff("admin@rentcar.md", UserRole.Admin);
        var login = await _h.Auth.LoginAsync(new LoginRequest("admin@rentcar.md", SecurityHarness.Password));
        var secret = login.Value.TwoFactorSetup!.Secret;
        var done = await _h.Auth.CompleteTwoFactorSetupAsync(new TwoFactorLoginRequest(login.Value.TwoFactorToken!, _h.Code(secret)));
        _h.Clock.Advance(TimeSpan.FromSeconds(30));
        return (user, secret, done.Value.RecoveryCodes!);
    }

    [Fact]
    public async Task With_2fa_the_password_is_followed_by_the_code_and_a_code_cannot_be_replayed()
    {
        var (_, secret, _) = await AdminWith2FaAsync();

        var step1 = await _h.Auth.LoginAsync(new LoginRequest("admin@rentcar.md", SecurityHarness.Password));
        Assert.True(step1.Value.TwoFactorRequired);
        Assert.Null(step1.Value.AccessToken);

        var code = _h.Code(secret);
        var signedIn = await _h.Auth.LoginWithTwoFactorAsync(new TwoFactorLoginRequest(step1.Value.TwoFactorToken!, code));
        Assert.NotNull(signedIn.Value.AccessToken);

        var again = await _h.Auth.LoginAsync(new LoginRequest("admin@rentcar.md", SecurityHarness.Password));
        var replay = await _h.Auth.LoginWithTwoFactorAsync(new TwoFactorLoginRequest(again.Value.TwoFactorToken!, code));
        Assert.Equal("Identity.TwoFactor.InvalidCode", replay.Error.Code);
    }

    [Fact]
    public async Task A_recovery_code_works_once()
    {
        var (_, _, recovery) = await AdminWith2FaAsync();

        async Task<Result<LoginResponse>> WithRecoveryAsync()
        {
            var step1 = await _h.Auth.LoginAsync(new LoginRequest("admin@rentcar.md", SecurityHarness.Password));
            return await _h.Auth.LoginWithTwoFactorAsync(new TwoFactorLoginRequest(step1.Value.TwoFactorToken!, recovery[0].ToLowerInvariant()));
        }

        Assert.True((await WithRecoveryAsync()).IsSuccess);
        Assert.True((await WithRecoveryAsync()).IsFailure);
    }

    [Fact]
    public async Task The_token_between_the_two_steps_cannot_be_forged_or_used_for_the_other_step()
    {
        var (user, secret, _) = await AdminWith2FaAsync();

        Assert.Equal("Identity.TwoFactor.InvalidToken", (await _h.Auth.LoginWithTwoFactorAsync(new TwoFactorLoginRequest("forged", _h.Code(secret)))).Error.Code);
        var setupToken = _h.Protector.CreateToken(user.Id, TwoFactorTokenPurpose.Setup, TimeSpan.FromMinutes(5));
        Assert.Equal("Identity.TwoFactor.InvalidToken", (await _h.Auth.LoginWithTwoFactorAsync(new TwoFactorLoginRequest(setupToken, _h.Code(secret)))).Error.Code);
    }

    [Fact]
    public async Task Five_failed_attempts_lock_the_account_for_15_minutes_even_for_the_right_password()
    {
        await _h.Auth.RegisterClientAsync(SecurityHarness.Client("ion@example.md"));

        for (var i = 1; i <= 4; i++)
        {
            Assert.Equal("Identity.InvalidCredentials", (await _h.Auth.LoginAsync(new LoginRequest("ion@example.md", "Wrong!Pass1"))).Error.Code);
        }

        var fifth = await _h.Auth.LoginAsync(new LoginRequest("ion@example.md", "Wrong!Pass1"));
        Assert.Equal(ErrorType.RateLimited, fifth.Error.Type);
        Assert.Equal("Identity.LockedOut", (await _h.Auth.LoginAsync(new LoginRequest("ion@example.md", SecurityHarness.Password))).Error.Code);

        _h.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.NotNull((await _h.Auth.LoginAsync(new LoginRequest("ion@example.md", SecurityHarness.Password))).Value.AccessToken);
        Assert.Equal(0, _h.Users.Users.Single().AccessFailedCount);
    }

    [Fact]
    public async Task Wrong_2fa_codes_count_towards_the_lockout()
    {
        var (user, _, _) = await AdminWith2FaAsync();

        for (var i = 0; i < 5; i++)
        {
            var step1 = await _h.Auth.LoginAsync(new LoginRequest("admin@rentcar.md", SecurityHarness.Password));
            if (step1.IsFailure) break;
            await _h.Auth.LoginWithTwoFactorAsync(new TwoFactorLoginRequest(step1.Value.TwoFactorToken!, "000000"));
        }

        Assert.True(user.IsLockedOut(_h.Clock.GetUtcNow().UtcDateTime));
    }

    [Fact]
    public async Task A_client_may_turn_2fa_on_and_off_but_an_operator_cannot_turn_it_off()
    {
        await _h.Auth.RegisterClientAsync(SecurityHarness.Client("ion@example.md"));
        var client = _h.Users.Users.Single();
        var account = _h.Account(client);

        var setup = await account.BeginTwoFactorSetupAsync();
        Assert.Equal("Identity.TwoFactor.InvalidCode", (await account.EnableTwoFactorAsync(new TwoFactorCodeRequest("000000"))).Error.Code);
        Assert.Equal(8, (await account.EnableTwoFactorAsync(new TwoFactorCodeRequest(_h.Code(setup.Value.Secret)))).Value.RecoveryCodes.Count);
        Assert.True((await _h.Auth.LoginAsync(new LoginRequest("ion@example.md", SecurityHarness.Password))).Value.TwoFactorRequired);

        _h.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True((await account.DisableTwoFactorAsync(new TwoFactorCodeRequest(_h.Code(setup.Value.Secret)))).IsSuccess);
        Assert.False(client.TwoFactorEnabled);

        var op = _h.AddStaff("op@rentcar.md", UserRole.Operator);
        Assert.Equal("Identity.TwoFactor.Required", (await _h.Account(op).DisableTwoFactorAsync(new TwoFactorCodeRequest("123456"))).Error.Code);
    }

    [Fact]
    public async Task Changing_the_password_checks_the_current_one_and_signs_out_every_session()
    {
        await _h.Auth.RegisterClientAsync(SecurityHarness.Client("ion@example.md"));
        var login = await _h.Auth.LoginAsync(new LoginRequest("ion@example.md", SecurityHarness.Password));
        var account = _h.Account(_h.Users.Users.Single());

        Assert.Equal("Identity.WrongPassword", (await account.ChangePasswordAsync(new ChangePasswordRequest("Nope!Pass123", "New!Passw0rd9"))).Error.Code);
        Assert.Equal(ErrorType.Validation, (await account.ChangePasswordAsync(new ChangePasswordRequest(SecurityHarness.Password, "short"))).Error.Type);
        Assert.True((await account.ChangePasswordAsync(new ChangePasswordRequest(SecurityHarness.Password, "New!Passw0rd9"))).IsSuccess);

        Assert.True((await _h.Auth.RefreshAsync(new RefreshTokenRequest(login.Value.RefreshToken!))).IsFailure);
        Assert.NotNull((await _h.Auth.LoginAsync(new LoginRequest("ion@example.md", "New!Passw0rd9"))).Value.AccessToken);
    }
}

public sealed class PasswordPolicyAndConsentTests
{
    private readonly SecurityHarness _h = new();

    [Theory]
    [InlineData("Short!1a")]          // < 10
    [InlineData("alllowercase!1")]    // no uppercase
    [InlineData("NoDigitsHere!!")]    // no digit
    [InlineData("NoSymbol12345")]     // no symbol
    [InlineData("Password123!")]      // too common
    [InlineData("Xion.popescu!9")]    // contains the e-mail name
    public async Task Weak_passwords_are_refused(string password)
    {
        var result = await _h.Auth.RegisterClientAsync(SecurityHarness.Client("ion.popescu@example.md", password));

        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Contains("Password", result.Error.Details!.Keys);
    }

    [Fact]
    public async Task Registration_requires_the_terms_and_the_data_processing_consent()
    {
        var result = await _h.Auth.RegisterClientAsync(SecurityHarness.Client("ion@example.md", terms: false, data: false));

        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Contains("AcceptTerms", result.Error.Details!.Keys);
        Assert.Contains("AcceptDataProcessing", result.Error.Details!.Keys);
    }

    [Fact]
    public async Task The_consents_are_recorded_with_version_time_and_ip()
    {
        await _h.Auth.RegisterClientAsync(SecurityHarness.Client("ion@example.md", marketing: true));

        var consents = _h.Users.Users.Single().CurrentConsents();
        Assert.Equal([ConsentType.Terms, ConsentType.DataProcessing, ConsentType.Marketing], consents.Select(c => c.Type));
        Assert.All(consents, c =>
        {
            Assert.True(c.Granted);
            Assert.Equal("2026-11", c.Version);
            Assert.Equal("203.0.113.7", c.IpAddress);
            Assert.Equal(_h.Clock.GetUtcNow().UtcDateTime, c.RecordedAt);
        });
    }
}
