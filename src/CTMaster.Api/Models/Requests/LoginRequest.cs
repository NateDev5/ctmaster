using System.ComponentModel.DataAnnotations;

namespace CTMaster.Api.Models.Requests;

/// <summary>Credentials the MVC app forwards to POST /api/auth/token.</summary>
public class LoginRequest
{
    [Required(ErrorMessage = "Please enter your email.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please enter your password.")]
    public string Password { get; set; } = string.Empty;
}
