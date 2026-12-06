using CTMaster.Api.Models;
using CTMaster.Api.Models.Dtos;
using CTMaster.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CTMaster.Api.Controllers;

/// <summary>
/// The Student Life (admin) flow: review requests, approve or reject them (FR-8,
/// with the conflict check run again on approve) and see the month calendar (FR-9).
/// </summary>
[ApiController]
[Route("api/admin/reservations")]
[Authorize(Roles = Roles.Admin)]
public class AdminReservationsController : ControllerBase
{
    /// <summary>How far back and ahead the list looks when no range is given.</summary>
    private static readonly TimeSpan DefaultLookBack = TimeSpan.FromDays(30);
    private static readonly TimeSpan DefaultLookAhead = TimeSpan.FromDays(365);

    private readonly IBookingService _bookings;
    private readonly TimeProvider _clock;

    public AdminReservationsController(IBookingService bookings, TimeProvider clock)
    {
        _bookings = bookings;
        _clock = clock;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Reservations in [from, to), optionally for one venue and/or status.
    /// Without a range: from 30 days ago to one year ahead. Use status=Pending for the review queue.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ReservationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int? venueId,
        [FromQuery] ReservationStatus? status,
        CancellationToken cancellationToken)
    {
        var rangeFrom = from ?? UtcNow - DefaultLookBack;
        var rangeTo = to ?? UtcNow + DefaultLookAhead;

        if (rangeTo <= rangeFrom)
        {
            return Problem("'to' must be after 'from'.", statusCode: StatusCodes.Status400BadRequest);
        }

        var reservations = await _bookings.GetInRangeAsync(rangeFrom, rangeTo, venueId, status, cancellationToken);
        return Ok(reservations.Select(r => ReservationDto.From(r, UtcNow)).ToList());
    }

    /// <summary>
    /// FR-9: the pending and approved reservations of one month (UTC), for the calendar view.
    /// Rejected and cancelled requests are left out.
    /// </summary>
    [HttpGet("calendar")]
    [ProducesResponseType<IReadOnlyList<ReservationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Calendar([FromQuery] int year, [FromQuery] int month, [FromQuery] int? venueId, CancellationToken cancellationToken)
    {
        if (year is < 2000 or > 2100 || month is < 1 or > 12)
        {
            return Problem("Give a valid year (2000–2100) and month (1–12).", statusCode: StatusCodes.Status400BadRequest);
        }

        var start = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var reservations = await _bookings.GetInRangeAsync(start, start.AddMonths(1), venueId, cancellationToken: cancellationToken);

        return Ok(reservations
            .Where(r => r.Status is ReservationStatus.Pending or ReservationStatus.Approved)
            .Select(r => ReservationDto.From(r, UtcNow))
            .ToList());
    }

    /// <summary>FR-8: approves a pending request. 409 if it now overlaps an approved reservation.</summary>
    [HttpPost("{id:int}/approve")]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Approve(int id, CancellationToken cancellationToken)
    {
        var result = await _bookings.ReloadOnSuccessAsync(
            await _bookings.ApproveAsync(id, cancellationToken), cancellationToken);
        return this.ToActionResult(result, r => Ok(ReservationDto.From(r, UtcNow)));
    }

    /// <summary>FR-8: rejects a pending request.</summary>
    [HttpPost("{id:int}/reject")]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reject(int id, CancellationToken cancellationToken)
    {
        var result = await _bookings.ReloadOnSuccessAsync(
            await _bookings.RejectAsync(id, cancellationToken), cancellationToken);
        return this.ToActionResult(result, r => Ok(ReservationDto.From(r, UtcNow)));
    }
}
