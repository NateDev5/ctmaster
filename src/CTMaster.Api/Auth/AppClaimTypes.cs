using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

namespace CTMaster.Api.Auth;

/// <summary>
/// Claim names used in CTMaster tokens. We keep the short JWT names ("sub", "role")
/// and turn off the bearer middleware's claim mapping, so the names are the same
/// in the token, in the MVC app and in the controllers.
/// </summary>
public static class AppClaimTypes
{
    public const string UserId = JwtRegisteredClaimNames.Sub;
    public const string Email = JwtRegisteredClaimNames.Email;
    public const string Name = JwtRegisteredClaimNames.Name;
    public const string Role = "role";
}

public static class ClaimsPrincipalExtensions
{
    /// <summary>The Identity user id of the caller (the token's "sub" claim).</summary>
    public static string GetUserId(this ClaimsPrincipal user) =>
        user.FindFirstValue(AppClaimTypes.UserId)
        ?? throw new InvalidOperationException("The token has no 'sub' claim.");
}
