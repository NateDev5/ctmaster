using CTMaster.Api.Data;
using CTMaster.Api.Models;
using CTMaster.Api.Services;
using CTMaster.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CTMaster.Tests;

/// <summary>
/// FR-4 under concurrency, on real SQL Server: several admins (or browser tabs)
/// approve overlapping requests for the same venue at the same moment.
///
/// The first test shows why a naive "check, then save" is not enough; the
/// second shows that BookingService lets exactly one approval through.
/// </summary>
public class BookingConcurrencyTests : IClassFixture<SqlServerFixture>
{
    private const int SimultaneousRequests = 8;

    // Every database read is delayed by this much, in both tests, to make the race easy to hit.
    private static readonly TimeSpan SlowReads = TimeSpan.FromMilliseconds(100);

    private static readonly DateTime EventStart = DateTime.UtcNow.Date.AddDays(30).AddHours(18);

    private readonly SqlServerFixture _sql;

    public BookingConcurrencyTests(SqlServerFixture sql) => _sql = sql;

    /// <summary>Creates N pending requests that all overlap the same 2-hour slot.</summary>
    private async Task<(int VenueId, List<int> RequestIds)> ArrangeOverlappingPendingRequestsAsync()
    {
        var (venueId, userId) = await _sql.AddVenueAndMemberAsync();
        await using var db = _sql.CreateContext();

        var requests = Enumerable.Range(0, SimultaneousRequests).Select(i => new Reservation
        {
            VenueId = venueId,
            UserId = userId,
            Title = $"Competing request {i}",
            // Each one is shifted by 10 minutes, so all of them overlap each other.
            StartTime = EventStart.AddMinutes(10 * i),
            EndTime = EventStart.AddMinutes(10 * i).AddHours(2),
            Status = ReservationStatus.Pending,
            CreatedAt = DateTime.UtcNow
        }).ToList();

        db.Reservations.AddRange(requests);
        await db.SaveChangesAsync();
        return (venueId, requests.Select(r => r.Id).ToList());
    }

    private async Task<int> CountApprovedAsync(int venueId)
    {
        await using var db = _sql.CreateContext();
        return await db.Reservations.CountAsync(r => r.VenueId == venueId && r.Status == ReservationStatus.Approved);
    }

    /// <summary>Starts all actions at the same instant, each on its own DbContext/connection.</summary>
    private static async Task RunSimultaneouslyAsync(IEnumerable<Func<Task>> actions)
    {
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = actions.Select(action => Task.Run(async () =>
        {
            await startGate.Task;
            await action();
        })).ToList();

        startGate.SetResult();
        await Task.WhenAll(tasks);
    }

    [SkippableFact]
    public async Task NaiveCheckThenSave_UnderConcurrency_AllowsDoubleBooking()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason);
        var (venueId, requestIds) = await ArrangeOverlappingPendingRequestsAsync();

        // What a naive implementation would do: no transaction, no lock.
        await RunSimultaneouslyAsync(requestIds.Select<int, Func<Task>>(id => async () =>
        {
            await using var db = _sql.CreateContext(SlowReads);
            var request = await db.Reservations.SingleAsync(r => r.Id == id);
            var conflict = await db.Reservations.AnyAsync(r =>
                r.VenueId == request.VenueId && r.Status == ReservationStatus.Approved && r.Id != id
                && r.StartTime < request.EndTime && request.StartTime < r.EndTime);
            if (!conflict)
            {
                request.Status = ReservationStatus.Approved;
                await db.SaveChangesAsync();
            }
        }));

        // Every request saw "no conflict" before any of them saved: the venue is double-booked.
        Assert.True(await CountApprovedAsync(venueId) > 1);
    }

    [SkippableFact]
    public async Task BookingService_SimultaneousApprovalsOfOverlappingRequests_ExactlyOneSucceeds()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason);
        var (venueId, requestIds) = await ArrangeOverlappingPendingRequestsAsync();
        var results = new System.Collections.Concurrent.ConcurrentBag<BookingResult>();

        await RunSimultaneouslyAsync(requestIds.Select<int, Func<Task>>(id => async () =>
        {
            await using var db = _sql.CreateContext(SlowReads);
            var service = new BookingService(db, TimeProvider.System, NullLogger<BookingService>.Instance);
            results.Add(await service.ApproveAsync(id));
        }));

        Assert.Equal(1, await CountApprovedAsync(venueId));
        Assert.Single(results, r => r.Succeeded);
        Assert.All(results.Where(r => !r.Succeeded), r => Assert.Equal(BookingError.Conflict, r.Error));
    }
}
