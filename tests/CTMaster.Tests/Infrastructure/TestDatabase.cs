using CTMaster.Api.Data;
using CTMaster.Api.Models;
using CTMaster.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace CTMaster.Tests.Infrastructure;

/// <summary>
/// A real relational database (SQLite in memory) wired with the same DI
/// registrations as the API, so tests exercise real SQL and transactions
/// instead of a fake. Each test gets a fresh, empty database.
/// The clock is a <see cref="FakeTimeProvider"/> so time rules are deterministic.
/// </summary>
public sealed class TestDatabase : IDisposable
{
    /// <summary>"Now" for every test: Tuesday 1 December 2026, 12:00 UTC.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    public const string MemberId = "member-1";
    public const string OtherMemberId = "member-2";

    private readonly SqliteConnection _connection;

    public TestDatabase()
    {
        // The in-memory database lives as long as this connection stays open.
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        Clock = new FakeTimeProvider(Now);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite(_connection));
        services.AddSingleton<TimeProvider>(Clock);
        services.AddScoped<IBookingService, BookingService>();

        Services = services.BuildServiceProvider();

        using var scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreated();
    }

    public FakeTimeProvider Clock { get; }

    public ServiceProvider Services { get; }

    /// <summary>A new DI scope (like one HTTP request) with its own DbContext.</summary>
    public IServiceScope CreateScope() => Services.CreateScope();

    /// <summary>Adds one category, two venues and two members.</summary>
    public async Task<TestData> AddBasicDataAsync()
    {
        using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var category = new Category { Name = "Auditoriums" };
        var main = new Venue { Name = "Main Auditorium", Location = "A", Capacity = 600, Category = category };
        var theatre = new Venue { Name = "Lecture Theatre A-101", Location = "A-101", Capacity = 200, Category = category };

        db.AddRange(category, main, theatre);
        db.Users.AddRange(
            new ApplicationUser { Id = MemberId, UserName = "m1@test.local", Email = "m1@test.local", FullName = "Member One" },
            new ApplicationUser { Id = OtherMemberId, UserName = "m2@test.local", Email = "m2@test.local", FullName = "Member Two" });
        await db.SaveChangesAsync();

        return new TestData(main.Id, theatre.Id);
    }

    /// <summary>Inserts a reservation directly, bypassing the rules (to arrange a test).</summary>
    public async Task<int> AddReservationAsync(int venueId, DateTime start, DateTime end, ReservationStatus status, string userId = MemberId)
    {
        using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var reservation = new Reservation
        {
            VenueId = venueId,
            UserId = userId,
            Title = "Arranged reservation",
            StartTime = start,
            EndTime = end,
            Status = status,
            CreatedAt = Now.UtcDateTime
        };
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();
        return reservation.Id;
    }

    public void Dispose()
    {
        Services.Dispose();
        _connection.Dispose();
    }
}

public sealed record TestData(int MainAuditoriumId, int TheatreId);
