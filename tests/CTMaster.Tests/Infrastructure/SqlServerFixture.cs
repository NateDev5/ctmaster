using System.Data.Common;
using CTMaster.Api.Data;
using CTMaster.Api.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CTMaster.Tests.Infrastructure;

/// <summary>
/// A throw-away SQL Server database built from the real Code First migrations,
/// for tests that need real locking (concurrency). Uses LocalDB on Windows, or
/// the server in the CTMASTER_TEST_SQLSERVER environment variable (for example
/// the SQL Server container from docker-compose). When neither is reachable,
/// the tests that use it are reported as skipped instead of failing.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private const string ServerVariable = "CTMASTER_TEST_SQLSERVER";

    public bool IsAvailable { get; private set; }

    public string SkipReason { get; private set; } = string.Empty;

    public string ConnectionString { get; }

    public SqlServerFixture()
    {
        var server = Environment.GetEnvironmentVariable(ServerVariable);
        if (string.IsNullOrWhiteSpace(server) && OperatingSystem.IsWindows())
        {
            server = @"Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True";
        }

        var builder = new SqlConnectionStringBuilder(server ?? string.Empty)
        {
            InitialCatalog = $"CTMaster_Tests_{Guid.NewGuid():N}"
        };
        ConnectionString = string.IsNullOrWhiteSpace(server) ? string.Empty : builder.ConnectionString;
    }

    public async Task InitializeAsync()
    {
        if (ConnectionString.Length == 0)
        {
            SkipReason = $"No SQL Server available: set {ServerVariable} to run the concurrency tests.";
            return;
        }

        try
        {
            await using var db = CreateContext();
            await db.Database.MigrateAsync();
            IsAvailable = true;
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            SkipReason = $"SQL Server not reachable ({ex.Message}).";
        }
    }

    public async Task DisposeAsync()
    {
        if (IsAvailable)
        {
            await using var db = CreateContext();
            await db.Database.EnsureDeletedAsync();
        }
    }

    /// <summary>A new context with its own connection, like a separate HTTP request.</summary>
    public ApplicationDbContext CreateContext(TimeSpan? commandDelay = null)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(ConnectionString);
        if (commandDelay is not null)
        {
            options.AddInterceptors(new SlowReadInterceptor(commandDelay.Value));
        }

        return new ApplicationDbContext(options.Options);
    }

    /// <summary>Adds a fresh venue (and a member to own reservations) and returns their ids.</summary>
    public async Task<(int VenueId, string UserId)> AddVenueAndMemberAsync()
    {
        await using var db = CreateContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var category = new Category { Name = $"Category {suffix}" };
        var venue = new Venue { Name = $"Venue {suffix}", Location = "Test", Capacity = 100, Category = category };
        var user = new ApplicationUser { UserName = $"{suffix}@test.local", Email = $"{suffix}@test.local", FullName = "Concurrency Tester" };
        db.AddRange(category, venue, user);
        await db.SaveChangesAsync();
        return (venue.Id, user.Id);
    }

    /// <summary>
    /// Slows every query result down a little, to widen the gap between
    /// "check" and "write" so the race window is easy to hit in a test.
    /// </summary>
    private sealed class SlowReadInterceptor(TimeSpan delay) : DbCommandInterceptor
    {
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            await Task.Delay(delay, cancellationToken);
            return result;
        }
    }
}
