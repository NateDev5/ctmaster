using System.ComponentModel.DataAnnotations;

namespace CTMaster.Api.Models;

/// <summary>
/// A member's request to use a venue for a time slot.
/// All times are stored in UTC.
/// </summary>
public class Reservation
{
    public int Id { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Please choose a venue.")]
    public int VenueId { get; set; }

    public Venue? Venue { get; set; }

    /// <summary>Identity user id of the member who made the request.</summary>
    [Required]
    public string UserId { get; set; } = string.Empty;

    public ApplicationUser? User { get; set; }

    [Required(ErrorMessage = "Please give your event a title.")]
    [StringLength(100, ErrorMessage = "The title cannot be longer than 100 characters.")]
    public string Title { get; set; } = string.Empty;

    [StringLength(500, ErrorMessage = "Notes cannot be longer than 500 characters.")]
    public string? Notes { get; set; }

    /// <summary>Start of the event, in UTC.</summary>
    public DateTime StartTime { get; set; }

    /// <summary>End of the event, in UTC. Always after <see cref="StartTime"/>.</summary>
    public DateTime EndTime { get; set; }

    public ReservationStatus Status { get; set; } = ReservationStatus.Pending;

    /// <summary>When the member sent the request (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the request was approved, rejected or cancelled (UTC).</summary>
    public DateTime? StatusChangedAt { get; set; }
}
