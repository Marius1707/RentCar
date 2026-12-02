using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RentCar.Modules.Contracts.Application;
using RentCar.Modules.Contracts.Domain.Templates;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Api;

/// <summary>
/// Rental contracts: the client (own contracts) and the company's staff (through the multi-tenant proxy).
/// Signing: request an OTP → sign with it; the drawn signature is uploaded at handover.
/// </summary>
[ApiController]
[Route("api/contracts")]
[Produces("application/json")]
[Authorize(Roles = Roles.Client + "," + Roles.AdminOrOperator)]
public sealed class ContractsController(IContractService contracts) : ControllerBase
{
    /// <summary>The contract of a booking (generated a few seconds after the booking is confirmed).</summary>
    [HttpGet("bookings/{bookingId:guid}")]
    [ProducesResponseType<ContractDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ForBooking(Guid bookingId, CancellationToken ct) => Respond(await contracts.GetForBookingAsync(bookingId, ct));

    [HttpGet("{contractId:guid}")]
    [ProducesResponseType<ContractDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid contractId, CancellationToken ct) => Respond(await contracts.GetAsync(contractId, ct));

    /// <summary>Sends a 6-digit signing code to the client (e-mail or SMS), valid 10 minutes, 3 tries. For an addendum, pass its id.</summary>
    [HttpPost("{contractId:guid}/otp")]
    [EnableRateLimiting(RateLimitPolicies.Otp)]
    [ProducesResponseType<OtpChallengeDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RequestOtp(Guid contractId, RequestOtpRequest request, CancellationToken ct) =>
        Respond(await contracts.RequestOtpAsync(contractId, request, ct));

    /// <summary>Signs the contract (or the addendum of the code) with the received code. Time, IP and content hash are kept.</summary>
    [HttpPost("{contractId:guid}/sign")]
    [ProducesResponseType<ContractDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Sign(Guid contractId, SignWithOtpRequest request, CancellationToken ct) =>
        Respond(await contracts.SignWithOtpAsync(contractId, request, Context(), ct));

    /// <summary>Signature drawn on the screen at handover (PNG, base64).</summary>
    [HttpPost("{contractId:guid}/handwritten-signature")]
    [RequestSizeLimit(3_000_000)]
    [ProducesResponseType<ContractDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Handwritten(Guid contractId, HandwrittenSignatureRequest request, CancellationToken ct) =>
        Respond(await contracts.AddHandwrittenSignatureAsync(contractId, request, Context(), ct));

    /// <summary>The full contract (signatures and addenda included) as PDF.</summary>
    [HttpGet("{contractId:guid}/pdf")]
    [Produces("application/pdf", "application/json")]
    public async Task<IActionResult> Pdf(Guid contractId, CancellationToken ct)
    {
        var result = await contracts.GetPdfAsync(contractId, ct);
        return result.IsSuccess ? File(result.Value.Content, "application/pdf", result.Value.FileName) : result.Error.ToProblem();
    }

    /// <summary>E-mails the PDF to the client.</summary>
    [HttpPost("{contractId:guid}/send")]
    [ProducesResponseType<ContractSentDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Send(Guid contractId, CancellationToken ct) => Respond(await contracts.SendByEmailAsync(contractId, ct));

    /// <summary>Every version of the contract (earlier ones are immutable snapshots), the current one last.</summary>
    [HttpGet("{contractId:guid}/versions")]
    [ProducesResponseType<IReadOnlyList<ContractVersionDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Versions(Guid contractId, CancellationToken ct) => Respond(await contracts.ListVersionsAsync(contractId, ct));

    [HttpGet("{contractId:guid}/versions/{version:int}")]
    [ProducesResponseType<ContractVersionDetailDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Version(Guid contractId, int version, CancellationToken ct) => Respond(await contracts.GetVersionAsync(contractId, version, ct));

    /// <summary>Differences between <paramref name="version"/> and <paramref name="with"/> (default: the current version).</summary>
    [HttpGet("{contractId:guid}/compare")]
    [ProducesResponseType<ContractComparisonDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Compare(Guid contractId, [FromQuery] int version, [FromQuery] int? with, CancellationToken ct) =>
        Respond(await contracts.CompareAsync(contractId, version, with, ct));

    private SignatureContext Context() => new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString());

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}

/// <summary>Terms and conditions template of a company (text with {{placeholders}}). Admin, or the company's operators.</summary>
[ApiController]
[Route("api/contracts")]
[Produces("application/json")]
[Authorize(Roles = Roles.AdminOrOperator)]
public sealed class ContractTemplatesController(IContractService contracts) : ControllerBase
{
    /// <summary>The company's template, or the platform default (IsDefault = true).</summary>
    [HttpGet("partners/{partnerId:guid}/template")]
    [ProducesResponseType<ContractTemplateDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid partnerId, CancellationToken ct) => Respond(await contracts.GetTemplateAsync(partnerId, ct));

    /// <summary>Replaces the template; applies to contracts generated from now on (signed contracts keep their text).</summary>
    [HttpPut("partners/{partnerId:guid}/template")]
    [ProducesResponseType<ContractTemplateDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid partnerId, ContractTemplateRequest request, CancellationToken ct) =>
        Respond(await contracts.UpdateTemplateAsync(partnerId, request, ct));

    /// <summary>The placeholders a template may use.</summary>
    [HttpGet("template-placeholders")]
    [ProducesResponseType<IReadOnlyList<PlaceholderDto>>(StatusCodes.Status200OK)]
    public IActionResult Placeholders() =>
        Ok(ContractPlaceholders.All.Select(p => new PlaceholderDto("{{" + p.Key + "}}", p.Value)).ToList());

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}
