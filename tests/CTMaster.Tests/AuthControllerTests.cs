using CTMaster.Api.Auth;
using CTMaster.Api.Controllers;
using CTMaster.Api.Data;
using CTMaster.Api.Models;
using CTMaster.Api.Models.Requests;
using CTMaster.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace CTMaster.Tests;

/// <summary>POST /api/auth/token against real Identity tables (SQLite in memory).</summary>
public sealed class AuthControllerTests : IAsyncLifetime
{
    private const string Email = "liam@test.local";
    private const string Password = "Correct-Horse-1";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite(_connection));
        services.AddIdentityCore<ApplicationUser>(o => o.Password.RequiredLength = 8)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        _services = services.BuildServiceProvider();

        using var scope = _services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        await roles.CreateAsync(new IdentityRole(Roles.Member));

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = Email, Email = Email, FullName = "Liam Tremblay" };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        await users.AddToRoleAsync(user, Roles.Member);
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<IActionResult> LoginAsync(string email, string password)
    {
        using var scope = _services.CreateScope();
        var tokens = new TokenService(Options.Create(TokenServiceTests.TestOptions()), new FakeTimeProvider(TestDatabase.Now));
        var controller = new AuthController(
            scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
            tokens,
            NullLogger<AuthController>.Instance)
        {
            ControllerContext = ControllerTestContext.Create()
        };
        return await controller.Token(new LoginRequest { Email = email, Password = password });
    }

    [Fact]
    public async Task Correct_credentials_return_a_token_with_the_member_role()
    {
        var result = Assert.IsType<OkObjectResult>(await LoginAsync(Email, Password));
        var token = Assert.IsType<TokenResponse>(result.Value);

        Assert.False(string.IsNullOrEmpty(token.AccessToken));
        Assert.Equal(Email, token.Email);
        Assert.Equal([Roles.Member], token.Roles);
    }

    [Theory]
    [InlineData(Email, "wrong-password")]
    [InlineData("nobody@test.local", Password)]
    public async Task Bad_credentials_return_401_with_the_same_message(string email, string password)
    {
        var result = Assert.IsType<ObjectResult>(await LoginAsync(email, password));
        var problem = Assert.IsType<ProblemDetails>(result.Value);

        Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
        Assert.Equal("Invalid email or password.", problem.Detail);
    }

    [Fact]
    public async Task Account_is_locked_after_five_failed_attempts()
    {
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(Email, "wrong-password");
        }

        // Even the right password is refused while the lockout lasts.
        var result = Assert.IsType<ObjectResult>(await LoginAsync(Email, Password));
        var problem = Assert.IsType<ProblemDetails>(result.Value);
        Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
        Assert.Contains("locked", problem.Detail);
    }
}
