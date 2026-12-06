using CTMaster.Api.Auth;
using CTMaster.Api.Models;
using CTMaster.Api.Models.Requests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace CTMaster.Api.Controllers;

/// <summary>
/// Login for the MVC app: it sends the user's credentials here and keeps the
/// returned JWT in its login cookie (steps ① and ② of the architecture sketch).
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private const string InvalidLogin = "Invalid email or password.";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ITokenService _tokens;
    private readonly ILogger<AuthController> _logger;

    public AuthController(UserManager<ApplicationUser> userManager, ITokenService tokens, ILogger<AuthController> logger)
    {
        _userManager = userManager;
        _tokens = tokens;
        _logger = logger;
    }

    /// <summary>Checks the credentials and returns a 60-minute JWT with the user's roles.</summary>
    /// <response code="200">The token and the user's profile.</response>
    /// <response code="401">Wrong email or password, or the account is locked.</response>
    [HttpPost("token")]
    [AllowAnonymous]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Token(LoginRequest request)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);

        // Same message for "no such user" and "wrong password", so the response
        // does not reveal which emails have an account.
        if (user is null)
        {
            return Problem(InvalidLogin, statusCode: StatusCodes.Status401Unauthorized);
        }

        if (await _userManager.IsLockedOutAsync(user))
        {
            return Problem("This account is temporarily locked after too many failed attempts. Try again later.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!await _userManager.CheckPasswordAsync(user, request.Password))
        {
            await _userManager.AccessFailedAsync(user);
            _logger.LogWarning("Failed login for user {UserId}.", user.Id);
            return Problem(InvalidLogin, statusCode: StatusCodes.Status401Unauthorized);
        }

        await _userManager.ResetAccessFailedCountAsync(user);

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(_tokens.CreateToken(user, roles));
    }

    /// <summary>The caller, as read from their token. Handy to check a token works.</summary>
    [HttpGet("me")]
    [ProducesResponseType<CurrentUserResponse>(StatusCodes.Status200OK)]
    public IActionResult Me() => Ok(new CurrentUserResponse(
        User.GetUserId(),
        User.FindFirst(AppClaimTypes.Email)?.Value ?? string.Empty,
        User.Identity?.Name ?? string.Empty,
        User.FindAll(AppClaimTypes.Role).Select(c => c.Value).ToList()));
}

public sealed record CurrentUserResponse(string UserId, string Email, string FullName, IReadOnlyList<string> Roles);
