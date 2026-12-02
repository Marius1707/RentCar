using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using RentCar.Modules.Identity.Application;
using RentCar.Modules.Identity.Domain.Users;
using RentCar.Modules.Identity.Infrastructure.Security;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;
using RentCar.Shared.Security;

namespace RentCar.Tests.Identity;

public sealed class AuthAndJwtTests
{
    private const string Password = "Secret123!x";

    private static readonly JwtOptions JwtOptions = new()
    {
        Issuer = "RentCar.Tests",
        Audience = "RentCar.Tests",
        SigningKey = "test-signing-key-that-is-long-enough-0123456789",
        AccessTokenMinutes = 15,
        RefreshTokenDays = 7
    };

    private readonly InMemoryUserRepository _users = new();
    private readonly PasswordHasher<User> _hasher = new();
    private readonly TestTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly JwtTokenService _tokens;
    private readonly AuthService _auth;
    private static readonly DataProtectionTwoFactorProtector Protector = new(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());

    public AuthAndJwtTests()
    {
        _tokens = new JwtTokenService(Options.Create(JwtOptions), _clock);
        _auth = new AuthService(
            _users,
            _hasher,
            _tokens,
            Protector,
            new TestRequestOrigin(),
            Options.Create(new IdentitySecurityOptions()),
            Options.Create(new IdentityPrivacyOptions()),
            _clock,
            new RegisterClientRequestValidator(_clock),
            new LoginRequestValidator());
    }

    // ---- Login / JWT ----

    [Fact]
    public async Task Registered_client_can_log_in_and_receives_valid_tokens()
    {
        var registered = await _auth.RegisterClientAsync(ClientRequest("ion@example.md"));
        Assert.True(registered.IsSuccess, registered.IsFailure ? registered.Error.Message : null);
        Assert.Equal(VerificationStatus.Pending, registered.Value.ClientProfile!.VerificationStatus);

        var login = await SignInAsync("ION@example.md ");

        Assert.True(login.IsSuccess);
        Assert.False(string.IsNullOrEmpty(login.Value.RefreshToken!));
        var principal = await ValidateAsync(login.Value.AccessToken!);
        Assert.Equal(registered.Value.Id.ToString(), principal.FindFirstValue(RentCarClaimTypes.UserId));
        Assert.Equal("ion@example.md", principal.FindFirstValue(RentCarClaimTypes.Email));
        Assert.True(principal.IsInRole(Roles.Client));
        Assert.Null(principal.FindFirstValue(RentCarClaimTypes.PartnerId));
    }

    [Fact]
    public async Task Password_is_stored_hashed()
    {
        await _auth.RegisterClientAsync(ClientRequest("hash@example.md"));

        var user = Assert.Single(_users.Users);
        Assert.NotEqual(Password, user.PasswordHash);
        Assert.Equal(PasswordVerificationResult.Success, _hasher.VerifyHashedPassword(user, user.PasswordHash, Password));
    }

    [Theory]
    [InlineData("ion@example.md", "WrongPass1")]
    [InlineData("nobody@example.md", Password)]
    public async Task Wrong_credentials_are_rejected_with_the_same_error(string email, string password)
    {
        await _auth.RegisterClientAsync(ClientRequest("ion@example.md"));

        var login = await _auth.LoginAsync(new LoginRequest(email, password));

        Assert.True(login.IsFailure);
        Assert.Equal(ErrorType.Unauthorized, login.Error.Type);
        Assert.Equal("Identity.InvalidCredentials", login.Error.Code);
    }

    [Fact]
    public async Task Operator_token_carries_role_and_partner()
    {
        var partnerId = Guid.NewGuid();
        AddStaff("op@autorent.md", UserRole.Operator, partnerId);

        var login = await SignInAsync("op@autorent.md");
        var principal = await ValidateAsync(login.Value.AccessToken!);

        Assert.True(principal.IsInRole(Roles.Operator));
        Assert.False(principal.IsInRole(Roles.Admin));
        Assert.Equal(partnerId.ToString(), principal.FindFirstValue(RentCarClaimTypes.PartnerId));

        // ICurrentUser (used by every module) reads the same claims.
        var currentUser = CurrentUserFor(principal);
        Assert.Equal(UserRole.Operator, currentUser.Role);
        Assert.Equal(partnerId, currentUser.PartnerId);
        Assert.Equal(login.Value.User!.Id, currentUser.UserId);
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        AddStaff("admin@rentcar.md", UserRole.Admin, null);
        var login = await SignInAsync("admin@rentcar.md");

        var otherKey = new JwtOptions { Issuer = JwtOptions.Issuer, Audience = JwtOptions.Audience, SigningKey = new string('x', 48) };
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(
            login.Value.AccessToken!, JwtTokenService.CreateValidationParameters(otherKey));

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Expired_access_token_is_rejected()
    {
        AddStaff("admin@rentcar.md", UserRole.Admin, null);
        _clock.Advance(TimeSpan.FromHours(-2)); // issue the token two hours ago
        var login = await SignInAsync("admin@rentcar.md");

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(
            login.Value.AccessToken!, JwtTokenService.CreateValidationParameters(JwtOptions));

        Assert.False(result.IsValid);
    }

    // ---- Refresh tokens ----

    [Fact]
    public async Task Refresh_rotates_the_refresh_token()
    {
        await _auth.RegisterClientAsync(ClientRequest("ion@example.md"));
        var login = await SignInAsync("ion@example.md");

        var refreshed = await _auth.RefreshAsync(new RefreshTokenRequest(login.Value.RefreshToken!));

        Assert.True(refreshed.IsSuccess);
        Assert.NotEqual(login.Value.RefreshToken!, refreshed.Value.RefreshToken);
        await ValidateAsync(refreshed.Value.AccessToken);
    }

    [Fact]
    public async Task Reusing_an_old_refresh_token_revokes_every_session()
    {
        await _auth.RegisterClientAsync(ClientRequest("ion@example.md"));
        var login = await SignInAsync("ion@example.md");
        var refreshed = await _auth.RefreshAsync(new RefreshTokenRequest(login.Value.RefreshToken!));

        var replay = await _auth.RefreshAsync(new RefreshTokenRequest(login.Value.RefreshToken!));
        Assert.Equal("Identity.RefreshTokenReused", replay.Error.Code);

        // The legitimately rotated token is now revoked too.
        var afterReplay = await _auth.RefreshAsync(new RefreshTokenRequest(refreshed.Value.RefreshToken));
        Assert.True(afterReplay.IsFailure);
    }

    [Fact]
    public async Task Expired_or_unknown_refresh_token_is_rejected()
    {
        await _auth.RegisterClientAsync(ClientRequest("ion@example.md"));
        var login = await SignInAsync("ion@example.md");

        Assert.Equal("Identity.InvalidRefreshToken", (await _auth.RefreshAsync(new RefreshTokenRequest("garbage"))).Error.Code);

        _clock.Advance(TimeSpan.FromDays(JwtOptions.RefreshTokenDays + 1));
        Assert.Equal("Identity.InvalidRefreshToken", (await _auth.RefreshAsync(new RefreshTokenRequest(login.Value.RefreshToken!))).Error.Code);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        await _auth.RegisterClientAsync(ClientRequest("ion@example.md"));
        var login = await SignInAsync("ion@example.md");

        await _auth.LogoutAsync(new RefreshTokenRequest(login.Value.RefreshToken!));

        Assert.True((await _auth.RefreshAsync(new RefreshTokenRequest(login.Value.RefreshToken!))).IsFailure);
    }

    // ---- Roles ----

    [Theory]
    [InlineData(UserRole.Admin, Roles.Admin, true)]
    [InlineData(UserRole.Operator, Roles.Admin, false)]
    [InlineData(UserRole.Operator, Roles.AdminOrOperator, true)]
    [InlineData(UserRole.Mechanic, Roles.AdminOrOperator, false)]
    [InlineData(UserRole.Mechanic, Roles.Staff, true)]
    [InlineData(UserRole.Client, Roles.Staff, false)]
    [InlineData(UserRole.Client, Roles.Client, true)]
    public async Task Authorization_policy_respects_the_role_in_the_token(UserRole role, string requiredRoles, bool expected)
    {
        var partnerId = role is UserRole.Operator or UserRole.Mechanic ? Guid.NewGuid() : (Guid?)null;
        if (role == UserRole.Client)
        {
            await _auth.RegisterClientAsync(ClientRequest("user@example.md"));
        }
        else
        {
            AddStaff("user@example.md", role, partnerId);
        }

        var login = await SignInAsync("user@example.md");
        var principal = await ValidateAsync(login.Value.AccessToken!);

        var authorization = new ServiceCollection().AddLogging().AddAuthorization()
            .BuildServiceProvider().GetRequiredService<IAuthorizationService>();
        var policy = new AuthorizationPolicyBuilder().RequireRole(requiredRoles.Split(',')).Build();

        var result = await authorization.AuthorizeAsync(principal, resource: null, policy);

        Assert.Equal(expected, result.Succeeded);
    }

    [Theory]
    [InlineData(UserRole.Operator, null)]
    [InlineData(UserRole.Mechanic, null)]
    public void Operator_and_mechanic_must_belong_to_a_partner(UserRole role, Guid? partnerId)
    {
        var result = User.CreateStaff("x@y.md", "A", "B", role, partnerId, DateTime.UtcNow);

        Assert.Equal("Identity.User.PartnerRequired", result.Error.Code);
    }

    [Fact]
    public void Admin_cannot_belong_to_a_partner_and_clients_are_not_staff()
    {
        Assert.Equal("Identity.User.PartnerNotAllowed",
            User.CreateStaff("a@y.md", "A", "B", UserRole.Admin, Guid.NewGuid(), DateTime.UtcNow).Error.Code);
        Assert.Equal("Identity.User.StaffRoleRequired",
            User.CreateStaff("c@y.md", "A", "B", UserRole.Client, null, DateTime.UtcNow).Error.Code);
    }

    // ---- helpers ----

    private void AddStaff(string email, UserRole role, Guid? partnerId)
    {
        var user = User.CreateStaff(email, "Staff", "User", role, partnerId, DateTime.UtcNow).Value;
        user.SetPasswordHash(_hasher.HashPassword(user, Password));
        _users.Add(user);
    }

    private static async Task<ClaimsPrincipal> ValidateAsync(string accessToken)
    {
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(
            accessToken, JwtTokenService.CreateValidationParameters(JwtOptions));

        Assert.True(result.IsValid, result.Exception?.Message);
        return new ClaimsPrincipal(result.ClaimsIdentity);
    }

    private static ICurrentUser CurrentUserFor(ClaimsPrincipal principal)
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        return new HttpContextCurrentUser(accessor);
    }

    private static RegisterClientRequest ClientRequest(string email) => new(
        email,
        Password,
        "Ion",
        "Popescu",
        "+37369000000",
        $"2{Random.Shared.NextInt64(100000000000, 999999999999)}",
        new DateOnly(1990, 5, 10),
        "MD123456",
        "B",
        new DateOnly(2010, 6, 1),
        AcceptTerms: true,
        AcceptDataProcessing: true);

    /// <summary>Signs in like a client app: password, then (Admin / Operator) the forced 2FA setup with the first authenticator code.</summary>
    private async Task<Result<LoginResponse>> SignInAsync(string email, string password = Password)
    {
        var login = await _auth.LoginAsync(new LoginRequest(email, password));
        if (login.IsFailure || !login.Value.TwoFactorSetupRequired) return login;

        var code = Totp.Code(login.Value.TwoFactorSetup!.Secret, Totp.TimeStep(_clock.GetUtcNow().UtcDateTime));
        return await _auth.CompleteTwoFactorSetupAsync(new TwoFactorLoginRequest(login.Value.TwoFactorToken!, code));
    }
}

internal sealed class TestRequestOrigin : IRequestOrigin
{
    public string? IpAddress => "203.0.113.7";
}
