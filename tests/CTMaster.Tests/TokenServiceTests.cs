using System.Security.Claims;
using CTMaster.Api.Auth;
using CTMaster.Api.Models;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using CTMaster.Tests.Infrastructure;

namespace CTMaster.Tests;

/// <summary>The JWT the API issues: signed, 60 minutes, with the user's id and roles.</summary>
public class TokenServiceTests
{
    public static JwtOptions TestOptions() => new()
    {
        Issuer = "CTMaster.Api",
        Audience = "CTMaster.Web",
        Key = "test-signing-key-that-is-at-least-32-chars",
        ExpiresMinutes = 60
    };

    private static readonly ApplicationUser User = new()
    {
        Id = "user-42",
        Email = "maya@test.local",
        UserName = "maya@test.local",
        FullName = "Maya Chen"
    };

    private static TokenService CreateService(JwtOptions options, FakeTimeProvider clock) =>
        new(Options.Create(options), clock);

    private static async Task<ClaimsIdentity?> ValidateAsync(string token, JwtOptions options, FakeTimeProvider clock)
    {
        var parameters = options.CreateValidationParameters();
        parameters.LifetimeValidator = (notBefore, expires, _, _) =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return (notBefore is null || notBefore <= now) && (expires is null || now < expires);
        };

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);
        return result.IsValid ? result.ClaimsIdentity : null;
    }

    [Fact]
    public async Task Token_validates_and_carries_user_id_name_and_roles()
    {
        var options = TestOptions();
        var clock = new FakeTimeProvider(TestDatabase.Now);

        var response = CreateService(options, clock).CreateToken(User, [Roles.Admin, Roles.Member]);
        var identity = await ValidateAsync(response.AccessToken, options, clock);

        Assert.NotNull(identity);
        var principal = new ClaimsPrincipal(identity);
        Assert.Equal("user-42", principal.GetUserId());
        Assert.Equal("Maya Chen", principal.Identity!.Name);
        Assert.True(principal.IsInRole(Roles.Admin));
        Assert.True(principal.IsInRole(Roles.Member));
        Assert.Equal(["Admin", "Member"], response.Roles);
    }

    [Fact]
    public async Task Token_expires_after_60_minutes()
    {
        var options = TestOptions();
        var clock = new FakeTimeProvider(TestDatabase.Now);

        var response = CreateService(options, clock).CreateToken(User, [Roles.Member]);
        Assert.Equal(TestDatabase.Now.UtcDateTime.AddMinutes(60), response.ExpiresAt);

        clock.Advance(TimeSpan.FromMinutes(59));
        Assert.NotNull(await ValidateAsync(response.AccessToken, options, clock));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(await ValidateAsync(response.AccessToken, options, clock));
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var clock = new FakeTimeProvider(TestDatabase.Now);
        var forger = TestOptions();
        forger.Key = "a-completely-different-key-of-32-chars!!";

        var forged = CreateService(forger, clock).CreateToken(User, [Roles.Admin]);

        Assert.Null(await ValidateAsync(forged.AccessToken, TestOptions(), clock));
    }
}
