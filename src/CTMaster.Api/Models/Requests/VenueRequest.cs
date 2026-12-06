using System.ComponentModel.DataAnnotations;

namespace CTMaster.Api.Models.Requests;

/// <summary>What an admin sends to create or edit a venue (FR-7).</summary>
public class VenueRequest
{
    [Required(ErrorMessage = "A venue name is required.")]
    [StringLength(100, MinimumLength = 3, ErrorMessage = "The venue name must be between 3 and 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "The description cannot be longer than 1000 characters.")]
    public string? Description { get; set; }

    [Required(ErrorMessage = "A location is required.")]
    [StringLength(100, ErrorMessage = "The location cannot be longer than 100 characters.")]
    public string Location { get; set; } = string.Empty;

    [Range(1, 5000, ErrorMessage = "Capacity must be between 1 and 5000 people.")]
    public int Capacity { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Please choose a category.")]
    public int CategoryId { get; set; }

    /// <summary>Set to false to stop new requests; set back to true to reactivate.</summary>
    public bool IsActive { get; set; } = true;
}
