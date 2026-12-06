using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace CTMaster.Api.Auth;

/// <summary>
/// Settings for the JWTs the API issues and accepts, bound from the "Jwt" section.
/// Issuer, audience and lifetime live in appsettings.json. The signing key is a
/// secret: locally it comes from <c>dotnet user-secrets</c>, in Docker / Azure from
/// the <c>Jwt__Key</c> environment variable (filled from Key Vault).
/// </summary>
public class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; set; } = string.Empty;

    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>HMAC-SHA256 signing key. At least 32 characters (256 bits).</summary>
    [Required(ErrorMessage = "Jwt:Key is not configured. Run: dotnet user-secrets set \"Jwt:Key\" \"<at least 32 random characters>\" --project src/CTMaster.Api")]
    [MinLength(32, ErrorMessage = "Jwt:Key must be at least 32 characters long.")]
    public string Key { get; set; } = string.Empty;

    /// <summary>Token lifetime. The proposal fixes it at 60 minutes.</summary>
    [Range(1, 1440)]
    public int ExpiresMinutes { get; set; } = 60;

    public SymmetricSecurityKey GetSigningKey() => new(Encoding.UTF8.GetBytes(Key));

    /// <summary>
    /// The validation rules used by the JWT bearer middleware (and by the tests),
    /// so issuing and checking a token always agree.
    /// </summary>
    public TokenValidationParameters CreateValidationParameters() => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = GetSigningKey(),
        ValidateLifetime = true,
        // Default is 5 minutes; keep a small allowance for clock drift only.
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = AppClaimTypes.Name,
        RoleClaimType = AppClaimTypes.Role
    };
}
