using System.ComponentModel.DataAnnotations;

namespace CTMaster.Api.Models;

/// <summary>
/// A family of venues, for example "Auditoriums" or "Outdoor Spaces".
/// Members filter the venue list by category (FR-2).
/// </summary>
public class Category
{
    public int Id { get; set; }

    [Required(ErrorMessage = "A category name is required.")]
    [StringLength(50, ErrorMessage = "The category name cannot be longer than 50 characters.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(300, ErrorMessage = "The description cannot be longer than 300 characters.")]
    public string? Description { get; set; }

    public ICollection<Venue> Venues { get; set; } = new List<Venue>();
}
