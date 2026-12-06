using CTMaster.Api.Auth;
using CTMaster.Api.Models;
using CTMaster.Api.Models.Dtos;
using CTMaster.Api.Models.Requests;
using CTMaster.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CTMaster.Api.Controllers;

/// <summary>
/// The member flow: request a venue (FR-3, conflict check FR-4), follow requests
/// in My Reservations (FR-6) and cancel up to 48 h before the event (FR-5).
/// All rules live in <see cref="IBookingService"/>; this controller only maps HTTP.
/// </summary>
[ApiController]
[Route("api/reservations")]
[Authorize(Roles = Roles.Member)]
public class ReservationsController : ControllerBase
{
    private readonly IBookingService _bookings;
    private readonly TimeProvider _clock;

    public ReservationsController(IBookingService bookings, TimeProvider clock)
    {
        _bookings = bookings;
        _clock = clock;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    private ReservationDto ToDto(Reservation reservation) => ReservationDto.From(reservation, UtcNow);

    /// <summary>FR-6: the caller's reservations, soonest first.</summary>
    [HttpGet("mine")]
    [ProducesResponseType<IReadOnlyList<ReservationDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine(CancellationToken cancellationToken)
    {
        var reservations = await _bookings.GetForUserAsync(User.GetUserId(), cancellationToken);
        return Ok(reservations.Select(ToDto).ToList());
    }

    /// <summary>One reservation. Members can only read their own; admins can read any.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken)
    {
        var reservation = await _bookings.GetByIdAsync(id, cancellationToken);
        if (reservation is null)
        {
            return Problem($"Reservation {id} was not found.", statusCode: StatusCodes.Status404NotFound);
        }

        if (reservation.UserId != User.GetUserId() && !User.IsInRole(Roles.Admin))
        {
            return Problem("You can only view your own reservations.", statusCode: StatusCodes.Status403Forbidden);
        }

        return Ok(ToDto(reservation));
    }

    /// <summary>
    /// FR-3: requests a venue. The request starts as Pending. Refused with 409 when it
    /// overlaps an approved reservation of the same venue (FR-4).
    /// </summary>
    [HttpPost]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(ReservationRequest request, CancellationToken cancellationToken)
    {
        var result = await _bookings.ReloadOnSuccessAsync(
            await _bookings.CreateAsync(User.GetUserId(), request, cancellationToken), cancellationToken);
        return this.ToActionResult(result, reservation =>
            CreatedAtAction(nameof(Get), new { id = reservation.Id }, ToDto(reservation)));
    }

    /// <summary>FR-5: the owner cancels a pending or approved reservation, at least 48 h before it starts.</summary>
    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(int id, CancellationToken cancellationToken)
    {
        var result = await _bookings.ReloadOnSuccessAsync(
            await _bookings.CancelAsync(id, User.GetUserId(), cancellationToken), cancellationToken);
        return this.ToActionResult(result, reservation => Ok(ToDto(reservation)));
    }
}
