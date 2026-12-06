using System.ComponentModel.DataAnnotations;

namespace CTMaster.Api.Models.Requests;

/// <summary>
/// What a member sends to request a venue (FR-3). Times are UTC
/// (e.g. "2026-12-10T19:00:00Z"); a time without a zone is read as UTC.
/// Validated with data annotations by [ApiController] and again by BookingService.
/// </summary>
public class ReservationRequest : IValidatableObject
{
    [Range(1, int.MaxValue, ErrorMessage = "Please choose a venue.")]
    public int VenueId { get; set; }

    [Required(ErrorMessage = "Please give your event a title.")]
    [StringLength(100, MinimumLength = 3, ErrorMessage = "The title must be between 3 and 100 characters.")]
    public string Title { get; set; } = string.Empty;

    [StringLength(500, ErrorMessage = "Notes cannot be longer than 500 characters.")]
    public string? Notes { get; set; }

    [Required(ErrorMessage = "Please choose a start time.")]
    public DateTime? StartTime { get; set; }

    [Required(ErrorMessage = "Please choose an end time.")]
    public DateTime? EndTime { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartTime is not null && EndTime is not null && EndTime <= StartTime)
        {
            yield return new ValidationResult(
                "The end time must be after the start time.",
                [nameof(EndTime)]);
        }
    }
}
