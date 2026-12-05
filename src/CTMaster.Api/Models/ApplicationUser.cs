using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace CTMaster.Api.Models;

/// <summary>
/// ASP.NET Identity user with the extra profile data CTMaster shows.
/// Roles are <see cref="Roles.Member"/> and <see cref="Roles.Admin"/>.
/// </summary>
public class ApplicationUser : IdentityUser
{
    [Required]
    [StringLength(100)]
    public string FullName { get; set; } = string.Empty;

    public ICollection<Reservation> Reservations { get; set; } = new List<Reservation>();
}
