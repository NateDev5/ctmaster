using CTMaster.Api.Data;
using CTMaster.Api.Models;
using CTMaster.Api.Models.Requests;
using CTMaster.Api.Services;
using CTMaster.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CTMaster.Tests;

/// <summary>
/// The two graded booking rules: conflict detection (FR-4), at create and at
/// approve, and the 48 h cancellation rule (FR-5).
/// </summary>
public class BookingServiceTests : IDisposable
{
    // An event on Thursday 10 December 2026, 18:00–20:00 UTC (9 days after "now").
    private static readonly DateTime EventStart = new(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EventEnd = EventStart.AddHours(2);

    private readonly TestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private async Task<T> WithServiceAsync<T>(Func<IBookingService, Task<T>> action)
    {
        using var scope = _database.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IBookingService>());
    }

    private static ReservationRequest Request(int venueId, DateTime start, DateTime end, string title = "Debate Finals") => new()
    {
        VenueId = venueId,
        Title = title,
        StartTime = start,
        EndTime = end
    };

    private async Task<Reservation> ReloadAsync(int reservationId)
    {
        using var scope = _database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == reservationId);
    }

    // ------------------------------------------------------ conflict rule (FR-4)

    [Theory]
    [InlineData(0, 2)]    // exactly the same slot
    [InlineData(-1, 1)]   // starts before, ends inside
    [InlineData(1, 3)]    // starts inside, ends after
    [InlineData(-1, 3)]   // covers the whole approved slot
    [InlineData(0.5, 1)]  // fully inside the approved slot
    public async Task Create_OverlapsApprovedReservation_IsRefusedWithConflict(double startOffsetHours, double endOffsetHours)
    {
        var data = await _database.AddBasicDataAsync();
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved, TestDatabase.OtherMemberId);

        var result = await WithServiceAsync(s => s.CreateAsync(TestDatabase.MemberId,
            Request(data.MainAuditoriumId, EventStart.AddHours(startOffsetHours), EventStart.AddHours(endOffsetHours))));

        Assert.False(result.Succeeded);
        Assert.Equal(BookingError.Conflict, result.Error);
    }

    [Fact]
    public async Task Create_BackToBackWithApprovedReservation_IsAllowed()
    {
        var data = await _database.AddBasicDataAsync();
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved);

        // Ends exactly when the approved one starts, and starts exactly when it ends.
        var before = await WithServiceAsync(s => s.CreateAsync(TestDatabase.MemberId, Request(data.MainAuditoriumId, EventStart.AddHours(-2), EventStart)));
        var after = await WithServiceAsync(s => s.CreateAsync(TestDatabase.MemberId, Request(data.MainAuditoriumId, EventEnd, EventEnd.AddHours(1))));

        Assert.True(before.Succeeded, before.Message);
        Assert.True(after.Succeeded, after.Message);
    }

    [Fact]
    public async Task Create_OverlapsOnlyPendingOrCancelledReservations_IsAllowed()
    {
        var data = await _database.AddBasicDataAsync();
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Pending, TestDatabase.OtherMemberId);
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Cancelled, TestDatabase.OtherMemberId);
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Rejected, TestDatabase.OtherMemberId);

        var result = await WithServiceAsync(s => s.CreateAsync(TestDatabase.MemberId, Request(data.MainAuditoriumId, EventStart, EventEnd)));

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(ReservationStatus.Pending, (await ReloadAsync(result.Reservation!.Id)).Status);
    }

    [Fact]
    public async Task Create_SameSlotInAnotherVenue_IsAllowed()
    {
        var data = await _database.AddBasicDataAsync();
        await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved);

        var result = await WithServiceAsync(s => s.CreateAsync(TestDatabase.MemberId, Request(data.TheatreId, EventStart, EventEnd)));

        Assert.True(result.Succeeded, result.Message);
    }

    [Fact]
    public async Task Approve_TwoOverlappingPendingRequests_SecondApprovalIsRefused()
    {
        // Both requests were accepted as Pending (no approved booking yet).
        // The conflict check must run again at approval time.
        var data = await _database.AddBasicDataAsync();
        var first = await WithServiceAsync(s => s.CreateAsync(TestDatabase.MemberId, Request(data.MainAuditoriumId, EventStart, EventEnd)));
        var second = await WithServiceAsync(s => s.CreateAsync(TestDatabase.OtherMemberId, Request(data.MainAuditoriumId, EventStart.AddHours(1), EventEnd.AddHours(1))));

        var firstApproval = await WithServiceAsync(s => s.ApproveAsync(first.Reservation!.Id));
        var secondApproval = await WithServiceAsync(s => s.ApproveAsync(second.Reservation!.Id));

        Assert.True(firstApproval.Succeeded, firstApproval.Message);
        Assert.Equal(ReservationStatus.Approved, (await ReloadAsync(first.Reservation!.Id)).Status);
        Assert.Equal(BookingError.Conflict, secondApproval.Error);
        Assert.Equal(ReservationStatus.Pending, (await ReloadAsync(second.Reservation!.Id)).Status);
    }

    // ------------------------------------------------- cancellation rule (FR-5)

    [Fact]
    public async Task Cancel_MoreThan48HoursBefore_IsAllowed()
    {
        var data = await _database.AddBasicDataAsync();
        var id = await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved);

        var result = await WithServiceAsync(s => s.CancelAsync(id, TestDatabase.MemberId));

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(ReservationStatus.Cancelled, (await ReloadAsync(id)).Status);
    }

    [Fact]
    public async Task Cancel_Exactly48HoursBefore_IsAllowed()
    {
        var data = await _database.AddBasicDataAsync();
        var id = await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved);
        _database.Clock.SetUtcNow(new DateTimeOffset(EventStart - BookingRules.CancellationNotice));

        var result = await WithServiceAsync(s => s.CancelAsync(id, TestDatabase.MemberId));

        Assert.True(result.Succeeded, result.Message);
    }

    [Fact]
    public async Task Cancel_LessThan48HoursBefore_IsRefused()
    {
        var data = await _database.AddBasicDataAsync();
        var id = await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved);
        // One minute too late.
        _database.Clock.SetUtcNow(new DateTimeOffset(EventStart - BookingRules.CancellationNotice).AddMinutes(1));

        var result = await WithServiceAsync(s => s.CancelAsync(id, TestDatabase.MemberId));

        Assert.Equal(BookingError.TooLateToCancel, result.Error);
        Assert.Equal(ReservationStatus.Approved, (await ReloadAsync(id)).Status);
    }

    [Fact]
    public async Task Cancel_SomeoneElsesReservation_IsForbidden()
    {
        var data = await _database.AddBasicDataAsync();
        var id = await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved, TestDatabase.OtherMemberId);

        var result = await WithServiceAsync(s => s.CancelAsync(id, TestDatabase.MemberId));

        Assert.Equal(BookingError.Forbidden, result.Error);
        Assert.Equal(ReservationStatus.Approved, (await ReloadAsync(id)).Status);
    }

    [Fact]
    public async Task Cancel_ApprovedReservation_FreesTheSlotForANewRequest()
    {
        var data = await _database.AddBasicDataAsync();
        var id = await _database.AddReservationAsync(data.MainAuditoriumId, EventStart, EventEnd, ReservationStatus.Approved);

        var blocked = await WithServiceAsync(s => s.CreateAsync(TestDatabase.OtherMemberId, Request(data.MainAuditoriumId, EventStart, EventEnd)));
        await WithServiceAsync(s => s.CancelAsync(id, TestDatabase.MemberId));
        var afterCancel = await WithServiceAsync(s => s.CreateAsync(TestDatabase.OtherMemberId, Request(data.MainAuditoriumId, EventStart, EventEnd)));

        Assert.Equal(BookingError.Conflict, blocked.Error);
        Assert.True(afterCancel.Succeeded, afterCancel.Message);
    }
}
