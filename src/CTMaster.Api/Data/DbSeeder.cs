using CTMaster.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CTMaster.Api.Data;

/// <summary>
/// Fills an empty database with the CTMaster demo data (FR-12):
/// 6 categories, 22 venues, the Member/Admin roles, 1 admin, 4 members and
/// 32 reservations.
///
/// The seeder is repeatable: every part checks what already exists, so running
/// it again (every API start-up) never creates duplicates. Reservation dates
/// are relative to the day the data is seeded, so a fresh database always has
/// past history, events inside the 48 h cancellation window and future requests.
/// </summary>
public class DbSeeder
{
    /// <summary>Configuration key holding the password given to every seeded account.</summary>
    public const string PasswordConfigKey = "Seed:DefaultPassword";

    public const string AdminEmail = "admin@ctmaster.local";

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _clock;
    private readonly ILogger<DbSeeder> _logger;

    public DbSeeder(
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        IConfiguration configuration,
        TimeProvider clock,
        ILogger<DbSeeder> logger)
    {
        _db = db;
        _userManager = userManager;
        _roleManager = roleManager;
        _configuration = configuration;
        _clock = clock;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await SeedRolesAsync();
        await SeedVenuesAsync(cancellationToken);
        await SeedUsersAsync();
        await SeedReservationsAsync(cancellationToken);
    }

    // ------------------------------------------------------------------ roles

    private async Task SeedRolesAsync()
    {
        foreach (var role in new[] { Roles.Member, Roles.Admin })
        {
            if (!await _roleManager.RoleExistsAsync(role))
            {
                EnsureSucceeded(await _roleManager.CreateAsync(new IdentityRole(role)), $"create role {role}");
            }
        }
    }

    // --------------------------------------------------- categories + venues

    private async Task SeedVenuesAsync(CancellationToken cancellationToken)
    {
        if (await _db.Categories.AnyAsync(cancellationToken))
        {
            return;
        }

        var auditoriums = new Category { Name = "Auditoriums", Description = "Tiered seating with stage, projector and sound system." };
        var gyms = new Category { Name = "Gyms", Description = "Indoor sports floors for games, tournaments and large gatherings." };
        var conference = new Category { Name = "Conference Halls", Description = "Rooms set up for meetings, panels and workshops." };
        var studios = new Category { Name = "Studios", Description = "Specialised rooms for music, dance, recording and art." };
        var outdoor = new Category { Name = "Outdoor Spaces", Description = "Open-air spaces on campus, weather permitting." };
        var lounges = new Category { Name = "Lounges", Description = "Casual spaces for socials and club meetings." };

        var venues = new List<Venue>
        {
            // Auditoriums (4)
            V("Main Auditorium", auditoriums, "Building A, ground floor", 650, "The largest room on campus, with a full stage, lighting rig and balcony."),
            V("Lecture Theatre A-101", auditoriums, "Building A, room 101", 220, "Tiered lecture theatre with dual projectors."),
            V("Lecture Theatre B-201", auditoriums, "Building B, room 201", 180, "Tiered lecture theatre with lecture capture."),
            V("Black Box Theatre", auditoriums, "Arts Building, basement", 120, "Flexible theatre space with movable seating."),

            // Gyms (4)
            V("Gymnasium A", gyms, "Sports Complex, level 1", 400, "Full-size basketball court with bleachers."),
            V("Gymnasium B", gyms, "Sports Complex, level 1", 300, "Multi-court gym for volleyball and basketball."),
            V("Double Gymnasium", gyms, "Sports Complex, level 2", 800, "Two connected courts, used for tournaments and exams."),
            V("Multisport Hall", gyms, "Sports Complex, level 2", 150, "Smaller hall for badminton, table tennis and fitness classes."),

            // Conference Halls (4)
            V("Conference Hall 1", conference, "Building C, level 3", 120, "Divisible hall with round tables and a projector."),
            V("Conference Hall 2", conference, "Building C, level 3", 90, "Hall with U-shaped tables, ideal for Model UN."),
            V("Board Room H-310", conference, "Building H, room 310", 24, "Board table with video-conference equipment."),
            V("Atrium Conference Centre", conference, "Main Atrium, mezzanine", 250, "Open conference space overlooking the atrium."),

            // Studios (4)
            V("Music Studio M-12", studios, "Music Wing, room 12", 30, "Rehearsal room with piano, drum kit and amplifiers."),
            V("Recording Studio M-14", studios, "Music Wing, room 14", 8, "Sound-proof booth and control room for recording and podcasts."),
            V("Dance Studio D-02", studios, "Arts Building, room D-02", 40, "Sprung floor, mirrors and sound system."),
            V("Art Studio C-220", studios, "Building C, room 220", 35, "Large tables, sinks and drying racks."),

            // Outdoor Spaces (3)
            V("Central Quad", outdoor, "Centre of campus", 1000, "Grass quad for fairs, festivals and outdoor events."),
            V("Sports Field", outdoor, "North side of campus", 1500, "Turf field with lights for evening games."),
            V("Rooftop Terrace", outdoor, "Building A, roof", 150, "Terrace with a view of the city, open May to October."),

            // Lounges (3)
            V("Student Lounge", lounges, "Student Centre, level 1", 120, "Sofas, TV screens and a kitchenette."),
            V("Graduate Lounge", lounges, "Student Centre, level 2", 60, "Quiet lounge with study tables."),
            V("Clubs Lounge", lounges, "Student Centre, level 2", 80, "Meeting space reserved for student clubs."),
        };

        _db.Categories.AddRange(auditoriums, gyms, conference, studios, outdoor, lounges);
        _db.Venues.AddRange(venues);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Seeded {CategoryCount} categories and {VenueCount} venues.", 6, venues.Count);
    }

    private static Venue V(string name, Category category, string location, int capacity, string description) => new()
    {
        Name = name,
        Category = category,
        Location = location,
        Capacity = capacity,
        Description = description,
        IsActive = true
    };

    // ------------------------------------------------------------------ users

    /// <summary>The seeded accounts. The admin also has the Member role (spec 3.1).</summary>
    public static readonly IReadOnlyList<(string Email, string FullName, string[] Roles)> SeedUsers =
    [
        (AdminEmail, "Student Life Admin", [Roles.Admin, Roles.Member]),
        ("maya.chen@ctmaster.local", "Maya Chen", [Roles.Member]),
        ("liam.tremblay@ctmaster.local", "Liam Tremblay", [Roles.Member]),
        ("sofia.rossi@ctmaster.local", "Sofia Rossi", [Roles.Member]),
        ("noah.gagnon@ctmaster.local", "Noah Gagnon", [Roles.Member]),
    ];

    private async Task SeedUsersAsync()
    {
        string? password = null;

        foreach (var (email, fullName, roles) in SeedUsers)
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user is null)
            {
                // The password is read from configuration (user-secrets locally,
                // Key Vault / app settings in Azure) so no password is committed.
                password ??= _configuration[PasswordConfigKey];
                if (string.IsNullOrWhiteSpace(password))
                {
                    throw new InvalidOperationException(
                        $"Cannot seed demo users: '{PasswordConfigKey}' is not configured. " +
                        $"Run: dotnet user-secrets set \"{PasswordConfigKey}\" \"<password>\" --project src/CTMaster.Api");
                }

                user = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    FullName = fullName
                };
                EnsureSucceeded(await _userManager.CreateAsync(user, password), $"create user {email}");
            }

            foreach (var role in roles)
            {
                if (!await _userManager.IsInRoleAsync(user, role))
                {
                    EnsureSucceeded(await _userManager.AddToRoleAsync(user, role), $"add {email} to {role}");
                }
            }
        }
    }

    // ----------------------------------------------------------- reservations

    private async Task SeedReservationsAsync(CancellationToken cancellationToken)
    {
        if (await _db.Reservations.AnyAsync(cancellationToken))
        {
            return;
        }

        var venues = await _db.Venues.ToDictionaryAsync(v => v.Name, v => v.Id, cancellationToken);
        var users = await _db.Users.ToDictionaryAsync(u => u.Email!, u => u.Id, cancellationToken);

        const string maya = "maya.chen@ctmaster.local";
        const string liam = "liam.tremblay@ctmaster.local";
        const string sofia = "sofia.rossi@ctmaster.local";
        const string noah = "noah.gagnon@ctmaster.local";

        const ReservationStatus approved = ReservationStatus.Approved;
        const ReservationStatus pending = ReservationStatus.Pending;
        const ReservationStatus rejected = ReservationStatus.Rejected;
        const ReservationStatus cancelled = ReservationStatus.Cancelled;

        // (venue, member, title, day offset from today, start hour UTC, hours, status)
        // Approved reservations never overlap on the same venue (checked by a test).
        var rows = new (string Venue, string User, string Title, int Day, int Hour, int Hours, ReservationStatus Status)[]
        {
            // Past events (history for "My reservations" and the calendar)
            ("Main Auditorium", sofia, "Fall Play Dress Rehearsal", -20, 22, 3, approved),
            ("Gymnasium B", noah, "Intramural Basketball Night", -18, 22, 2, approved),
            ("Conference Hall 1", maya, "Debate Practice Tournament", -15, 14, 6, approved),
            ("Lecture Theatre A-101", liam, "Robotics Info Session", -12, 17, 2, approved),
            ("Central Quad", maya, "Club Fair Booth", -10, 15, 5, rejected),
            ("Student Lounge", liam, "Robotics Social", -8, 21, 3, cancelled),
            ("Dance Studio D-02", sofia, "Choreography Workshop", -5, 18, 2, approved),
            ("Gymnasium A", noah, "Basketball Tryouts", -3, 21, 3, approved),

            // Inside the 48 h window: cancelling these must be refused (demo)
            ("Music Studio M-12", sofia, "Band Rehearsal", 1, 19, 2, approved),
            ("Board Room H-310", maya, "Debate Club Executive Meeting", 1, 16, 1, approved),
            ("Gymnasium B", noah, "Practice Scrimmage", 1, 22, 2, pending),

            // Upcoming approved events
            ("Lecture Theatre A-101", maya, "Public Speaking Workshop", 3, 18, 2, approved),
            ("Recording Studio M-14", sofia, "Podcast Recording", 3, 15, 2, approved),
            ("Student Lounge", sofia, "Theatre Society Movie Night", 4, 23, 3, approved),
            ("Multisport Hall", noah, "Badminton Social", 4, 20, 2, approved),
            ("Lecture Theatre B-201", liam, "Guest Talk: Autonomous Robots", 5, 18, 2, approved),
            ("Gymnasium A", noah, "Basketball Home Game", 6, 23, 2, approved),
            ("Conference Hall 2", maya, "Model UN Committee Session", 7, 14, 7, approved),
            ("Atrium Conference Centre", maya, "Career Panel", 9, 17, 3, approved),
            ("Main Auditorium", sofia, "Winter Showcase", 10, 23, 3, approved),
            ("Double Gymnasium", noah, "Charity Dodgeball Tournament", 12, 18, 5, approved),
            ("Main Auditorium", liam, "Robotics Competition Finals", 14, 14, 8, approved),
            ("Central Quad", maya, "Winter Carnival", 21, 16, 6, approved),

            // Pending requests waiting for an admin
            ("Graduate Lounge", maya, "Study Group Marathon", 5, 14, 6, pending),
            ("Art Studio C-220", sofia, "Set Painting Session", 6, 19, 3, pending),
            // These two overlap each other: approving one must make the other fail (demo)
            ("Gymnasium A", noah, "Volleyball Practice", 8, 22, 2, pending),
            ("Gymnasium A", liam, "Robotics Demo Setup", 8, 23, 2, pending),
            ("Conference Hall 1", maya, "Debate Club Workshop", 11, 15, 3, pending),
            ("Sports Field", noah, "Flag Football Game", 13, 19, 2, pending),
            ("Rooftop Terrace", liam, "End-of-Term Social", 16, 22, 3, pending),

            // Other outcomes
            ("Clubs Lounge", liam, "Robotics Planning Meeting", 2, 22, 2, cancelled),
            ("Black Box Theatre", sofia, "Improv Night", 15, 23, 2, rejected),
        };

        var now = _clock.GetUtcNow().UtcDateTime;
        var today = now.Date;

        foreach (var row in rows)
        {
            var start = today.AddDays(row.Day).AddHours(row.Hour);
            var createdAt = (start < now ? start : now).AddDays(-5);

            _db.Reservations.Add(new Reservation
            {
                VenueId = venues[row.Venue],
                UserId = users[row.User],
                Title = row.Title,
                StartTime = start,
                EndTime = start.AddHours(row.Hours),
                Status = row.Status,
                CreatedAt = createdAt,
                StatusChangedAt = row.Status == pending ? null : createdAt.AddDays(1)
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Seeded {ReservationCount} reservations.", rows.Length);
    }

    private static void EnsureSucceeded(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Seeding failed to {action}: {errors}");
        }
    }
}
