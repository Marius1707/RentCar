using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RentCar.Modules.Identity.Application;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Identity.Api;

/// <summary>Registration, login and token refresh. Public.</summary>
[ApiController]
[Route("api/identity/auth")]
[Produces("application/json")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Auth)]
public sealed class AuthController(IAuthService auth) : ControllerBase
{
    /// <summary>Self-registration of a client. Documents start as Pending until an operator reviews them.</summary>
    [HttpPost("register")]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegisterClientRequest request, CancellationToken cancellationToken)
    {
        var result = await auth.RegisterClientAsync(request, cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.Error.ToProblem();
    }

    /// <summary>
    /// Password step. Returns the tokens, or <c>twoFactorRequired</c> (send the code to <c>login/2fa</c>), or
    /// <c>twoFactorSetupRequired</c> for Admin / Operator without 2FA (add <c>twoFactorSetup.otpAuthUri</c> to the authenticator,
    /// then send its first code to <c>login/2fa/setup</c>). 5 failures lock the account for 15 minutes (429).
    /// </summary>
    [HttpPost("login")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken) =>
        ToResponse(await auth.LoginAsync(request, cancellationToken));

    /// <summary>Second step: the 6-digit code of the authenticator app, or a recovery code.</summary>
    [HttpPost("login/2fa")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> LoginTwoFactor(TwoFactorLoginRequest request, CancellationToken cancellationToken) =>
        ToResponse(await auth.LoginWithTwoFactorAsync(request, cancellationToken));

    /// <summary>Forced setup at the first sign-in of Admin / Operator: the first code enables 2FA; returns tokens and recovery codes.</summary>
    [HttpPost("login/2fa/setup")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> LoginTwoFactorSetup(TwoFactorLoginRequest request, CancellationToken cancellationToken) =>
        ToResponse(await auth.CompleteTwoFactorSetupAsync(request, cancellationToken));

    /// <summary>Exchanges a refresh token for a new access + refresh token pair (the old refresh token is revoked).</summary>
    [HttpPost("refresh")]
    [ProducesResponseType<AuthTokensResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(RefreshTokenRequest request, CancellationToken cancellationToken) =>
        ToResponse(await auth.RefreshAsync(request, cancellationToken));

    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        var result = await auth.LogoutAsync(request, cancellationToken);
        return result.IsSuccess ? NoContent() : result.Error.ToProblem();
    }

    private IActionResult ToResponse<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>The authenticated user's own account.</summary>
[ApiController]
[Route("api/identity/me")]
[Produces("application/json")]
[Authorize]
public sealed class ProfileController(IUserService users, IAccountSecurityService security, IPrivacyService privacy) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await users.GetCurrentAsync(cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }

    /// <summary>Language of the notifications: "ro", "ru" or "en".</summary>
    [HttpPut("language")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetLanguage(LanguageRequest request, CancellationToken cancellationToken)
    {
        var result = await users.SetMyLanguageAsync(request.Language, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }

    /// <summary>Updates the client profile. Changing identity or licence data sends the documents back to Pending.</summary>
    [HttpPut("profile")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateProfile(UpdateClientProfileRequest request, CancellationToken cancellationToken)
    {
        var result = await users.UpdateMyProfileAsync(request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }

    // ---- Security ----

    /// <summary>Changes the password (policy: 10+ characters, upper / lower case, digit, symbol); other sessions are signed out.</summary>
    [HttpPost("password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct) => NoContentOr(await security.ChangePasswordAsync(request, ct));

    /// <summary>Starts the 2FA setup: secret + otpauth:// URI for Google Authenticator (show it as a QR code).</summary>
    [HttpPost("2fa/setup")]
    [ProducesResponseType<TwoFactorSetupDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> BeginTwoFactor(CancellationToken ct) => Respond(await security.BeginTwoFactorSetupAsync(ct));

    /// <summary>Confirms the setup with the first code; returns the recovery codes (shown once).</summary>
    [HttpPost("2fa/enable")]
    [ProducesResponseType<RecoveryCodesDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> EnableTwoFactor(TwoFactorCodeRequest request, CancellationToken ct) => Respond(await security.EnableTwoFactorAsync(request, ct));

    /// <summary>Turns 2FA off (clients and mechanics only; mandatory for Admin / Operator).</summary>
    [HttpPost("2fa/disable")]
    public async Task<IActionResult> DisableTwoFactor(TwoFactorCodeRequest request, CancellationToken ct) => NoContentOr(await security.DisableTwoFactorAsync(request, ct));

    [HttpPost("2fa/recovery-codes")]
    [ProducesResponseType<RecoveryCodesDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RecoveryCodes(TwoFactorCodeRequest request, CancellationToken ct) => Respond(await security.RegenerateRecoveryCodesAsync(request, ct));

    // ---- Privacy (GDPR / Law no. 133) ----

    [HttpGet("consents")]
    [ProducesResponseType<IReadOnlyList<ConsentDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Consents(CancellationToken ct) => Respond(await privacy.GetMyConsentsAsync(ct));

    /// <summary>Gives or withdraws the (optional) marketing consent.</summary>
    [HttpPut("consents/marketing")]
    [ProducesResponseType<IReadOnlyList<ConsentDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Marketing(MarketingConsentRequest request, CancellationToken ct) => Respond(await privacy.SetMarketingConsentAsync(request, ct));

    /// <summary>Photo of the identity card or the driving licence (JPEG / PNG, base64); deleted automatically after the retention period.</summary>
    [HttpPost("documents/photos")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<DocumentPhotoDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> UploadPhoto(DocumentPhotoRequest request, CancellationToken ct)
    {
        var result = await privacy.UploadDocumentPhotoAsync(request, ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.Error.ToProblem();
    }

    [HttpGet("documents/photos")]
    [ProducesResponseType<IReadOnlyList<DocumentPhotoDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Photos(CancellationToken ct) => Respond(await privacy.ListDocumentPhotosAsync(null, ct));

    /// <summary>All my personal data (ZIP: one JSON per module + document photos).</summary>
    [HttpGet("data-export")]
    [Authorize(Roles = Roles.Client)]
    public async Task<IActionResult> Export(CancellationToken ct)
    {
        var result = await privacy.ExportAsync(null, ct);
        return result.IsSuccess ? File(result.Value.Content, "application/zip", result.Value.FileName) : result.Error.ToProblem();
    }

    /// <summary>Right to erasure: the account is closed and personal data anonymised in every module (invoices and signed contracts are kept, by law).</summary>
    [HttpPost("erasure")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<ErasureResultDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Erase(CancellationToken ct) => Respond(await privacy.EraseAsync(null, ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();

    private IActionResult NoContentOr(Result result) => result.IsSuccess ? NoContent() : result.Error.ToProblem();
}

/// <summary>Client review: document verification (Operator/Admin) and blacklist (Admin).</summary>
[ApiController]
[Route("api/identity/clients")]
[Produces("application/json")]
[Authorize(Roles = Roles.AdminOrOperator)]
public sealed class ClientsController(IUserService users, IPrivacyService privacy, DocumentRetentionService retention) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<UserDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] ClientListQuery query, CancellationToken cancellationToken) =>
        ToResponse(await users.ListClientsAsync(query, cancellationToken));

    [HttpGet("{clientId:guid}")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid clientId, CancellationToken cancellationToken) =>
        ToResponse(await users.GetAsync(clientId, cancellationToken));

    [HttpPost("{clientId:guid}/documents/approve")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ApproveDocuments(Guid clientId, CancellationToken cancellationToken) =>
        ToResponse(await users.ApproveDocumentsAsync(clientId, cancellationToken));

    [HttpPost("{clientId:guid}/documents/reject")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RejectDocuments(Guid clientId, RejectDocumentsRequest request, CancellationToken cancellationToken) =>
        ToResponse(await users.RejectDocumentsAsync(clientId, request, cancellationToken));

    [HttpPost("{clientId:guid}/blacklist")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Blacklist(Guid clientId, BlacklistClientRequest request, CancellationToken cancellationToken) =>
        ToResponse(await users.BlacklistAsync(clientId, request, cancellationToken));

    [HttpDelete("{clientId:guid}/blacklist")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveFromBlacklist(Guid clientId, CancellationToken cancellationToken) =>
        ToResponse(await users.RemoveFromBlacklistAsync(clientId, cancellationToken));

    /// <summary>Photos of the client's identity documents (for the verification).</summary>
    [HttpGet("{clientId:guid}/documents/photos")]
    [ProducesResponseType<IReadOnlyList<DocumentPhotoDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Photos(Guid clientId, CancellationToken ct) => ToResponse(await privacy.ListDocumentPhotosAsync(clientId, ct));

    [HttpGet("{clientId:guid}/documents/photos/{photoId:guid}")]
    public async Task<IActionResult> Photo(Guid clientId, Guid photoId, CancellationToken ct)
    {
        var result = await privacy.GetDocumentPhotoAsync(clientId, photoId, ct);
        return result.IsSuccess ? File(result.Value.Content, result.Value.ContentType) : result.Error.ToProblem();
    }

    /// <summary>Export of a client's personal data (Admin, e.g. on a written request).</summary>
    [HttpGet("{clientId:guid}/data-export")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Export(Guid clientId, CancellationToken ct)
    {
        var result = await privacy.ExportAsync(clientId, ct);
        return result.IsSuccess ? File(result.Value.Content, "application/zip", result.Value.FileName) : result.Error.ToProblem();
    }

    /// <summary>Erasure of a client's personal data (Admin).</summary>
    [HttpPost("{clientId:guid}/erasure")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<ErasureResultDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Erase(Guid clientId, CancellationToken ct) => ToResponse(await privacy.EraseAsync(clientId, ct));

    /// <summary>Runs the retention job now: identity document photos past the retention period are deleted (Admin).</summary>
    [HttpPost("documents/retention/run")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> RunRetention(CancellationToken ct) => Ok(await retention.RunAsync(ct));

    private IActionResult ToResponse<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>Staff accounts (Operator, Mechanic, Admin). Admin only.</summary>
[ApiController]
[Route("api/identity/users")]
[Produces("application/json")]
[Authorize(Roles = Roles.Admin)]
public sealed class UsersController(IUserService users, IIdentityAdminService admin) : ControllerBase
{
    /// <summary>Every user (staff and clients), by role, company, active, locked out, text.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<UserDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] UserListQuery query, CancellationToken cancellationToken) => Respond(await admin.ListUsersAsync(query, cancellationToken));

    /// <summary>The account can no longer sign in and its sessions end (the reason goes to the audit journal).</summary>
    [HttpPost("{userId:guid}/deactivate")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Deactivate(Guid userId, AdminReasonRequest request, CancellationToken cancellationToken) =>
        Respond(await admin.DeactivateAsync(userId, request, cancellationToken));

    [HttpPost("{userId:guid}/activate")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Activate(Guid userId, CancellationToken cancellationToken) => Respond(await admin.ActivateAsync(userId, cancellationToken));

    /// <summary>Ends the lockout after too many failed sign-ins.</summary>
    [HttpPost("{userId:guid}/unlock")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Unlock(Guid userId, CancellationToken cancellationToken) => Respond(await admin.UnlockAsync(userId, cancellationToken));

    /// <summary>Removes the user's 2FA (lost phone) and ends its sessions; Admin / Operator set it up again at the next sign-in.</summary>
    [HttpPost("{userId:guid}/two-factor/reset")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ResetTwoFactor(Guid userId, AdminReasonRequest request, CancellationToken cancellationToken) =>
        Respond(await admin.ResetTwoFactorAsync(userId, request, cancellationToken));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();

    [HttpPost]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateStaff(CreateStaffUserRequest request, CancellationToken cancellationToken)
    {
        var result = await users.CreateStaffAsync(request, cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { userId = result.Value.Id }, result.Value)
            : result.Error.ToProblem();
    }

    [HttpGet("{userId:guid}")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid userId, CancellationToken cancellationToken)
    {
        var result = await users.GetAsync(userId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
    }
}

/// <summary>Corporate (B2B) accounts: company, framework contract, monthly invoicing, drivers. Admin only.</summary>
[ApiController]
[Route("api/identity/corporate-accounts")]
[Produces("application/json")]
[Authorize(Roles = Roles.AdminOrOperator)] // operators read the B2B accounts of their drivers; changes are Admin-only
public sealed class CorporateAccountsController(ICorporateAccountService accounts) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<CorporateAccountDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => Respond(await accounts.ListAsync(ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<CorporateAccountDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Respond(await accounts.GetAsync(id, ct));

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<CorporateAccountDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(CorporateAccountRequest request, CancellationToken ct)
    {
        var result = await accounts.CreateAsync(request, ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.Error.ToProblem();
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<CorporateAccountDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, CorporateAccountRequest request, CancellationToken ct) => Respond(await accounts.UpdateAsync(id, request, ct));

    /// <summary>Links a client (driver) to the account: B2B prices, bank transfer, monthly invoice.</summary>
    [HttpPost("{id:guid}/drivers")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<CorporateAccountDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AddDriver(Guid id, CorporateDriverRequest request, CancellationToken ct) => Respond(await accounts.AddDriverAsync(id, request, ct));

    [HttpDelete("{id:guid}/drivers/{userId:guid}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<CorporateAccountDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveDriver(Guid id, Guid userId, CancellationToken ct) => Respond(await accounts.RemoveDriverAsync(id, userId, ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>The platform Admin's journals: actions of the Admins, GDPR requests, consent versions.</summary>
[ApiController]
[Route("api/identity/admin")]
[Produces("application/json")]
[Authorize(Roles = Roles.Admin)]
public sealed class IdentityAdminController(IIdentityAdminService admin) : ControllerBase
{
    [HttpGet("audit")]
    [ProducesResponseType<PagedResult<AdminAuditEntryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Audit([FromQuery] AdminAuditQuery query, CancellationToken cancellationToken) => Respond(await admin.ListAuditAsync(query, cancellationToken));

    [HttpGet("privacy-requests")]
    [ProducesResponseType<PagedResult<PrivacyRequestDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PrivacyRequests([FromQuery] PrivacyRequestQuery query, CancellationToken cancellationToken) =>
        Respond(await admin.ListPrivacyRequestsAsync(query, cancellationToken));

    [HttpGet("consents")]
    [ProducesResponseType<ConsentOverviewDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Consents(CancellationToken cancellationToken) => Respond(await admin.GetConsentsAsync(cancellationToken));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}
