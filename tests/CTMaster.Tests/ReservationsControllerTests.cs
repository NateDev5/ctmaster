using System.Security.Claims;
using CTMaster.Api.Auth;
using CTMaster.Api.Controllers;
using CTMaster.Api.Models;
using CTMaster.Api.Models.Dtos;
using CTMaster.Api.Models.Requests;
using CTMaster.Api.Services;
using CTMaster.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CTMaster.Tests;

/// <summary>
/// The reservation controllers on top of the real BookingService: the caller's
/// identity comes from the token claims, and booking errors become the right HTTP codes.
/// </summary>
public sealed class ReservationsControllerTests : IDisposable
{
    private static readonly DateTime EventStart = new(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EventEnd = EventStart.AddHours(2);

    private readonly TestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private static ClaimsPrincipal Caller(string userId, params string[] roles)
    {
        var claims = new List<Claim> { new(AppClaimTypes.UserId, userId) };
        claims.AddRange(roles.Select(r => new Claim(AppClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test", AppClaimTypes.Name, AppClaimTypes.Role));
    }

    private async Task<IActionResult> AsMemberAsync(string userId, Func<ReservationsController, Task<IActionResult>> action, bool admin = false)
    {
        using var scope = _database.CreateScope();
        var controller = new ReservationsController(scope.ServiceProvider.GetRequiredService<IBookingService>(), _database.Clock)
        {
            ControllerContext = ControllerTestContext.Create(
                admin ? Caller(userId, Roles.Member, Roles.Admin) : Caller(userId, Roles.Member))
        };
        return await action(controller);
    }

    private async Task<IActionResult> AsAdminAsync(Func<AdminReservationsController, Task<IActionResult>> action)
    {
        using var scope = _database.CreateScope();
        var controller = new AdminReservationsController(scope.ServiceProvider.GetRequiredService<IBookingService>(), _database.Clock)
        {
            ControllerContext = ControllerTestContext.Create(Caller("admin-1", Roles.Member, Roles.Admin))
        };
        return await action(controller);
    }

    private static ReservationRequest Request(int venueId) => new()
    {
        VenueId = venueId,
        Title = "Robotics Showcase",
        StartTime = EventStart,
        EndTime = EventEnd
    };

    private static int StatusOf(IActionResult result) => Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode!.Value;

    [Fact]
    public async Task Create_returns_201_with_a_pending_reservation_owned_by_the_caller()
    {
        var data = await _database.AddBasicDataAsync();

        var result = await AsMemberAsync(TestDatabase.MemberId, c => c.Create(Request(data.MainAuditoriumId), default));

        var created = Assert.IsType<CreatedAtActionResult>(result);
        var dto = Assert.IsType<ReservationDto>(created.Value);
        Assert.Equal(ReservationStatus.Pending, dto.Status);
        Assert.Equal(TestDatabase.MemberId, dto.UserId);
        Assert.Equal("Main Auditorium", dto.VenueName);
        Assert.Equal(DateTimeKind.Utc, dto.StartTime.Kind);
        Assert.True(dto.CanCancel);
    }

    [Fact]
    public async Task Create_over_an_approved_slot_returns_409()
    {
        var data = await _database.AddBasicDataAsync();
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved, TestDatabase.OtherMemberId);

        var result = await AsMemberAsync(TestDatabase.MemberId, c => c.Create(Request(data.MainAuditoriumId), default));

        Assert.Equal(StatusCodes.Status409Conflict, StatusOf(result));
    }

    [Fact]
    public async Task Cancelling_someone_elses_reservation_returns_403()
    {
        var data = await _database.AddBasicDataAsync();
        var id = await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Pending, TestDatabase.OtherMemberId);

        var result = await AsMemberAsync(TestDatabase.MemberId, c => c.Cancel(id, default));

        Assert.Equal(StatusCodes.Status403Forbidden, StatusOf(result));
    }

    [Fact]
    public async Task Cancelling_inside_48_hours_returns_400()
    {
        var data = await _database.AddBasicDataAsync();
        var soon = TestDatabase.Now.UtcDateTime.AddHours(24);
        var id = await _database.AddReservationAsync(data.MainAuditoriumId, soon, soon.AddHours(2), ReservationStatus.Approved);

        var result = await AsMemberAsync(TestDatabase.MemberId, c => c.Cancel(id, default));

        Assert.Equal(StatusCodes.Status400BadRequest, StatusOf(result));
    }

    [Fact]
    public async Task Mine_returns_only_the_callers_reservations()
    {
        var data = await _database.AddBasicDataAsync();
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Pending);
        await _database.AddReservationAsync(data.TheatreId, EventStart, EventEnd, ReservationStatus.Pending, TestDatabase.OtherMemberId);

        var result = Assert.IsType<OkObjectResult>(await AsMemberAsync(TestDatabase.MemberId, c => c.Mine(default)));
        var list = Assert.IsAssignableFrom<IReadOnlyList<ReservationDto>>(result.Value);

        Assert.Single(list);
        Assert.Equal(TestDatabase.MemberId, list[0].UserId);
    }

    [Fact]
    public async Task Get_is_forbidden_for_other_members_but_allowed_for_admins()
    {
        var data = await _database.AddBasicDataAsync();
        var id = await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Pending, TestDatabase.OtherMemberId);

        var asMember = await AsMemberAsync(TestDatabase.MemberId, c => c.Get(id, default));
        var asAdmin = await AsMemberAsync("admin-1", c => c.Get(id, default), admin: true);

        Assert.Equal(StatusCodes.Status403Forbidden, StatusOf(asMember));
        Assert.IsType<OkObjectResult>(asAdmin);
    }

    [Fact]
    public async Task Approving_over_an_approved_slot_returns_409()
    {
        var data = await _database.AddBasicDataAsync();
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved, TestDatabase.OtherMemberId);
        var pending = await _database.AddReservationAsync(data.MainAuditoriumId, EventStart.AddHours(1), EventEnd.AddHours(1), ReservationStatus.Pending);

        var result = await AsAdminAsync(c => c.Approve(pending, default));

        Assert.Equal(StatusCodes.Status409Conflict, StatusOf(result));
    }

    [Fact]
    public async Task Calendar_leaves_out_rejected_and_cancelled_requests()
    {
        var data = await _database.AddBasicDataAsync();
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved);
        await _database.AddReservationAsync(data.TheatreId, EventStart, EventEnd, ReservationStatus.Pending);
        await _database.AddReservationAsync(data.TheatreId, EventStart.AddDays(1), EventEnd.AddDays(1), ReservationStatus.Rejected);
        await _database.AddReservationAsync(data.TheatreId, EventStart.AddDays(2), EventEnd.AddDays(2), ReservationStatus.Cancelled);

        var result = Assert.IsType<OkObjectResult>(await AsAdminAsync(c => c.Calendar(2026, 12, null, default)));
        var list = Assert.IsAssignableFrom<IReadOnlyList<ReservationDto>>(result.Value);

        Assert.Equal(2, list.Count);
        Assert.All(list, r => Assert.True(r.Status is ReservationStatus.Approved or ReservationStatus.Pending));
    }
}
