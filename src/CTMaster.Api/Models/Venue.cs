using System.ComponentModel.DataAnnotations;

namespace CTMaster.Api.Models;

/// <summary>
/// A campus space that can be reserved (the "resource" of the specification).
/// </summary>
public class Venue
{
    public int Id { get; set; }

    [Required(ErrorMessage = "A venue name is required.")]
    [StringLength(100, ErrorMessage = "The venue name cannot be longer than 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "The description cannot be longer than 1000 characters.")]
    public string? Description { get; set; }

    [Required(ErrorMessage = "A location is required.")]
    [StringLength(100, ErrorMessage = "The location cannot be longer than 100 characters.")]
    public string Location { get; set; } = string.Empty;

    [Range(1, 5000, ErrorMessage = "Capacity must be between 1 and 5000 people.")]
    public int Capacity { get; set; }

    /// <summary>
    /// Inactive venues stay in the database (old reservations point to them)
    /// but cannot receive new reservation requests.
    /// </summary>
    public bool IsActive { get; set; } = true;

    [Range(1, int.MaxValue, ErrorMessage = "Please choose a category.")]
    public int CategoryId { get; set; }

    public Category? Category { get; set; }

    /// <summary>
    /// Incremented by <c>BookingService</c> at the start of every booking write
    /// for this venue. The UPDATE takes an exclusive row lock that is held until
    /// the transaction commits, so two requests for the same venue are handled
    /// one after the other instead of at the same time. See BookingService.
    /// </summary>
    public int BookingVersion { get; set; }

    public ICollection<Reservation> Reservations { get; set; } = new List<Reservation>();
}
