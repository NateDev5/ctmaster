using CTMaster.Api.Models;
using CTMaster.Api.Models.Dtos;
using CTMaster.Api.Models.Requests;
using CTMaster.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CTMaster.Api.Controllers;

/// <summary>FR-2: browse and search venues, and see when a venue is taken.</summary>
[ApiController]
[Route("api/venues")]
[Authorize]
public class VenuesController : ControllerBase
{
    /// <summary>Longest range the availability endpoint returns in one call.</summary>
    public static readonly TimeSpan MaxAvailabilityRange = TimeSpan.FromDays(62);

    private readonly IVenueService _venues;
    private readonly IBookingService _bookings;

    public VenuesController(IVenueService venues, IBookingService bookings)
    {
        _venues = venues;
        _bookings = bookings;
    }

    /// <summary>Lists active venues, filtered by name, category and/or a free time range.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<VenueDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Search([FromQuery] VenueSearchQuery query, CancellationToken cancellationToken)
    {
        // Only Student Life sees deactivated venues.
        query.IncludeInactive &= User.IsInRole(Roles.Admin);
        return Ok(await _venues.SearchAsync(query, cancellationToken));
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType<VenueDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken)
    {
        var venue = await _venues.GetAsync(id, includeInactive: User.IsInRole(Roles.Admin), cancellationToken);
        return venue is null
            ? Problem($"Venue {id} was not found.", statusCode: StatusCodes.Status404NotFound)
            : Ok(venue);
    }

    /// <summary>
    /// The pending and approved slots of a venue in [from, to), so members can pick
    /// a free time. Only approved slots block a new request (FR-4).
    /// </summary>
    [HttpGet("{id:int}/availability")]
    [ProducesResponseType<IReadOnlyList<BusySlotDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Availability(int id, [FromQuery] DateTime from, [FromQuery] DateTime to, CancellationToken cancellationToken)
    {
        if (to <= from)
        {
            return Problem("'to' must be after 'from'.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (to - from > MaxAvailabilityRange)
        {
            return Problem($"The range cannot be longer than {MaxAvailabilityRange.TotalDays:0} days.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (await _venues.GetAsync(id, includeInactive: true, cancellationToken) is null)
        {
            return Problem($"Venue {id} was not found.", statusCode: StatusCodes.Status404NotFound);
        }

        var reservations = await _bookings.GetInRangeAsync(from, to, id, cancellationToken: cancellationToken);

        var slots = reservations
            .Where(r => r.Status is ReservationStatus.Pending or ReservationStatus.Approved)
            .Select(r => new BusySlotDto(AsUtc(r.StartTime), AsUtc(r.EndTime), r.Status))
            .ToList();

        return Ok(slots);
    }

    // ------------------------------------------------------------ admin (FR-7)

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<VenueDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(VenueRequest request, CancellationToken cancellationToken)
    {
        var result = await _venues.CreateAsync(request, cancellationToken);
        return ToActionResult(result, venue => CreatedAtAction(nameof(Get), new { id = venue.Id }, venue));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<VenueDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(int id, VenueRequest request, CancellationToken cancellationToken)
    {
        var result = await _venues.UpdateAsync(id, request, cancellationToken);
        return ToActionResult(result, Ok);
    }

    /// <summary>Deactivates the venue (it is kept for reservation history).</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deactivate(int id, CancellationToken cancellationToken)
    {
        var result = await _venues.DeactivateAsync(id, cancellationToken);
        return ToActionResult(result, _ => NoContent());
    }

    private IActionResult ToActionResult(VenueResult result, Func<VenueDto, IActionResult> onSuccess)
    {
        if (result.Succeeded)
        {
            return onSuccess(result.Venue!);
        }

        var status = result.Error switch
        {
            VenueError.NotFound => StatusCodes.Status404NotFound,
            VenueError.DuplicateName => StatusCodes.Status409Conflict,
            VenueError.UnknownCategory => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError
        };
        return Problem(result.Message, statusCode: status);
    }

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
