using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RentCar.Modules.Bookings.Application;
using RentCar.Shared.Api;
using RentCar.Shared.Auth;
using RentCar.Shared.Results;

namespace RentCar.Modules.Bookings.Api;

/// <summary>Public search and the client's own bookings.</summary>
[ApiController]
[Route("api/booking")]
[Produces("application/json")]
public sealed class BookingsController(IClientBookingService bookings) : ControllerBase
{
    /// <summary>Vehicles free at a location for an interval (buffer and RCA/ITP included), with their price. Public.</summary>
    [HttpGet("availability")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Public)]
    [ProducesResponseType<IReadOnlyList<AvailableVehicleDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Availability([FromQuery] AvailabilityQuery query, CancellationToken ct) => Respond(await bookings.SearchAvailableAsync(query, ct));

    /// <summary>Creates a booking and holds the vehicle for 15 minutes until payment.</summary>
    [HttpPost("bookings")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<BookingDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateBookingRequest request, CancellationToken ct) => Created(await bookings.CreateAsync(request, ct));

    [HttpGet("my-bookings")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<IReadOnlyList<BookingSummaryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine(CancellationToken ct) => Respond(await bookings.ListMineAsync(ct));

    [HttpGet("my-bookings/{bookingId:guid}")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMine(Guid bookingId, CancellationToken ct) => Respond(await bookings.GetMineAsync(bookingId, ct));

    /// <summary>Pays a held booking (card, through Payments). The booking then waits for the operator's confirmation.</summary>
    [HttpPost("my-bookings/{bookingId:guid}/pay")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Pay(Guid bookingId, PayBookingRequest request, CancellationToken ct) => Respond(await bookings.PayAsync(bookingId, request, ct));

    /// <summary>Cancels a booking; the company's cancellation policy decides the penalty.</summary>
    [HttpPost("my-bookings/{bookingId:guid}/cancel")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid bookingId, ReasonRequest request, CancellationToken ct) => Respond(await bookings.CancelAsync(bookingId, request, ct));

    /// <summary>"Book the same again": same vehicle, locations and extras, for a new interval.</summary>
    [HttpPost("my-bookings/{bookingId:guid}/rebook")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<BookingDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Rebook(Guid bookingId, RebookRequest request, CancellationToken ct) => Created(await bookings.RebookAsync(bookingId, request, ct));

    /// <summary>Penalty and refund if the booking were cancelled now (read-only; shown before the client confirms).</summary>
    [HttpGet("my-bookings/{bookingId:guid}/cancellation-preview")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<CancellationPreviewDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CancellationPreview(Guid bookingId, CancellationToken ct) => Respond(await bookings.PreviewCancellationAsync(bookingId, ct));

    /// <summary>Extends the client's active rental if the vehicle is free afterwards (priced and charged; otherwise 409 with alternatives).</summary>
    [HttpPost("my-bookings/{bookingId:guid}/extend")]
    [Authorize(Roles = Roles.Client)]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Extend(Guid bookingId, ExtendBookingRequest request, CancellationToken ct) => Respond(await bookings.ExtendAsync(bookingId, request, ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();

    private IActionResult Created<T>(Result<T> result) => result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.Error.ToProblem();
}

/// <summary>Operator back-office (Admin, or the Operator of the booking's company — multi-tenant proxy).</summary>
[ApiController]
[Route("api/booking/operator")]
[Produces("application/json")]
[Authorize(Roles = Roles.AdminOrOperator)]
public sealed class OperatorBookingsController(IBookingOperatorService operations) : ControllerBase
{
    [HttpGet("bookings")]
    [ProducesResponseType<PagedResult<OperatorBookingListItemDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] OperatorBookingQuery query, CancellationToken ct) => Respond(await operations.ListAsync(query, ct));

    [HttpGet("bookings/{bookingId:guid}")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid bookingId, CancellationToken ct) => Respond(await operations.GetAsync(bookingId, ct));

    /// <summary>The audit journal of every booking (Admin: all companies, filter by partnerId; Operator: its company).</summary>
    [HttpGet("audit")]
    [ProducesResponseType<PagedResult<GlobalAuditEntryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchAudit([FromQuery] AuditSearchQuery query, CancellationToken ct) => Respond(await operations.SearchAuditAsync(query, ct));

    /// <summary>Audit log of the booking (every command, who, when, parameters, undo).</summary>
    [HttpGet("bookings/{bookingId:guid}/audit")]
    [ProducesResponseType<IReadOnlyList<AuditEntryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Audit(Guid bookingId, CancellationToken ct) => Respond(await operations.GetAuditAsync(bookingId, ct));

    [HttpPost("bookings/{bookingId:guid}/confirm")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Confirm(Guid bookingId, CancellationToken ct) => Respond(await operations.ConfirmAsync(bookingId, ct));

    [HttpPost("bookings/{bookingId:guid}/reject")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(Guid bookingId, ReasonRequest request, CancellationToken ct) => Respond(await operations.RejectAsync(bookingId, request, ct));

    /// <summary>Extends an active rental; 409 with alternative vehicles when the car is booked afterwards.</summary>
    [HttpPost("bookings/{bookingId:guid}/extend")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Extend(Guid bookingId, ExtendBookingRequest request, CancellationToken ct) => Respond(await operations.ExtendAsync(bookingId, request, ct));

    [HttpPost("bookings/{bookingId:guid}/cancel")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid bookingId, ReasonRequest request, CancellationToken ct) => Respond(await operations.CancelAsync(bookingId, request, ct));

    [HttpPost("bookings/{bookingId:guid}/no-show")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> NoShow(Guid bookingId, CancellationToken ct) => Respond(await operations.MarkNoShowAsync(bookingId, ct));

    [HttpPost("bookings/{bookingId:guid}/reassign")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reassign(Guid bookingId, ReassignVehicleRequest request, CancellationToken ct) => Respond(await operations.ReassignAsync(bookingId, request, ct));

    /// <summary>Undoes the last action on the booking (confirm, extend, reassign).</summary>
    [HttpPost("bookings/{bookingId:guid}/undo")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Undo(Guid bookingId, CancellationToken ct) => Respond(await operations.UndoLastAsync(bookingId, ct));

    /// <summary>Handover (facade): contract, deposit, pickup inspection, booking Active, vehicle Rented.</summary>
    [HttpPost("bookings/{bookingId:guid}/start-rental")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> StartRental(Guid bookingId, StartRentalRequest request, CancellationToken ct) => Respond(await operations.StartRentalAsync(bookingId, request, ct));

    /// <summary>Return (facade): return inspection, fees, deposit, booking Completed.</summary>
    /// <summary>The fees FinishRental would charge for these readings (km, fuel, lateness, cleaning, fines, approved damages) and the deposit split. Read-only.</summary>
    [HttpPost("bookings/{bookingId:guid}/return-preview")]
    [ProducesResponseType<ReturnPreviewDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ReturnPreview(Guid bookingId, ReturnPreviewRequest request, CancellationToken ct) => Respond(await operations.PreviewReturnAsync(bookingId, request, ct));

    [HttpPost("bookings/{bookingId:guid}/finish-rental")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> FinishRental(Guid bookingId, FinishRentalRequest request, CancellationToken ct) => Respond(await operations.FinishRentalAsync(bookingId, request, ct));

    /// <summary>Booking policy of a company (hold, buffer, cancellation tiers, eligibility, fees); defaults if none stored.</summary>
    [HttpGet("partners/{partnerId:guid}/policy")]
    [ProducesResponseType<BookingPolicyDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPolicy(Guid partnerId, CancellationToken ct) => Respond(await operations.GetPolicyAsync(partnerId, ct));

    [HttpPut("partners/{partnerId:guid}/policy")]
    [ProducesResponseType<BookingPolicyDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePolicy(Guid partnerId, BookingPolicyRequest request, CancellationToken ct) => Respond(await operations.UpdatePolicyAsync(partnerId, request, ct));

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem();
}
