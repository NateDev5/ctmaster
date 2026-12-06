using System.ComponentModel.DataAnnotations;
using System.Data;
using CTMaster.Api.Data;
using CTMaster.Api.Models;
using CTMaster.Api.Models.Requests;
using Microsoft.EntityFrameworkCore;

namespace CTMaster.Api.Services;

/// <summary>
/// Implements the booking rules on top of EF Core.
///
/// <para><b>Why double-booking is impossible, even with simultaneous requests.</b>
/// A plain "check, then insert" is not enough: two requests can both run the
/// check before either one saves, both see a free slot, and both get approved.
/// To prevent that, every write that can change a venue's schedule (create,
/// approve, reject, cancel) runs inside one database transaction that starts by
/// updating that venue's row (<c>BookingVersion + 1</c>). The UPDATE takes an
/// exclusive lock on the row until the transaction commits or rolls back, so a
/// second request for the same venue waits at that line. When it continues, the
/// first request is already committed and its overlap check sees it.
/// Requests for different venues lock different rows and do not wait for each other.</para>
/// </summary>
public class BookingService : IBookingService
{
    private readonly ApplicationDbContext _db;
    private readonly TimeProvider _clock;
    private readonly ILogger<BookingService> _logger;

    public BookingService(ApplicationDbContext db, TimeProvider clock, ILogger<BookingService> logger)
    {
        _db = db;
        _clock = clock;
        _logger = logger;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ create

    public async Task<BookingResult> CreateAsync(string userId, ReservationRequest request, CancellationToken cancellationToken = default)
    {
        var errors = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), errors, validateAllProperties: true))
        {
            return BookingResult.Fail(BookingError.Validation, string.Join(" ", errors.Select(e => e.ErrorMessage)));
        }

        var start = ToUtc(request.StartTime!.Value);
        var end = ToUtc(request.EndTime!.Value);

        if (start <= UtcNow)
        {
            return BookingResult.Fail(BookingError.Validation, "The start time must be in the future.");
        }

        return await InVenueLockAsync(request.VenueId, async venue =>
        {
            if (!venue.IsActive)
            {
                return BookingResult.Fail(BookingError.Validation, $"{venue.Name} is not accepting reservations.");
            }

            if (await HasApprovedOverlapAsync(venue.Id, start, end, excludeReservationId: null, cancellationToken))
            {
                _logger.LogInformation("Reservation request refused: {Venue} is already booked between {Start} and {End}.", venue.Name, start, end);
                return BookingResult.Fail(BookingError.Conflict, $"{venue.Name} is already booked for part of this time slot.");
            }

            var reservation = new Reservation
            {
                VenueId = venue.Id,
                UserId = userId,
                Title = request.Title.Trim(),
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                StartTime = start,
                EndTime = end,
                Status = ReservationStatus.Pending,
                CreatedAt = UtcNow
            };
            _db.Reservations.Add(reservation);
            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Reservation {ReservationId} requested for {Venue} by user {UserId}.", reservation.Id, venue.Name, userId);
            return BookingResult.Success(reservation);
        }, cancellationToken);
    }

    // ----------------------------------------------------------------- approve

    public async Task<BookingResult> ApproveAsync(int reservationId, CancellationToken cancellationToken = default)
    {
        return await InReservationLockAsync(reservationId, async (reservation, venue) =>
        {
            if (reservation.Status != ReservationStatus.Pending)
            {
                return BookingResult.Fail(BookingError.InvalidState, $"Only pending requests can be approved (this one is {reservation.Status}).");
            }

            if (reservation.StartTime <= UtcNow)
            {
                return BookingResult.Fail(BookingError.InvalidState, "This request has already started and can no longer be approved.");
            }

            // Second conflict check: another request for this slot may have been approved since this one was created.
            if (await HasApprovedOverlapAsync(venue.Id, reservation.StartTime, reservation.EndTime, reservation.Id, cancellationToken))
            {
                _logger.LogInformation("Approval of reservation {ReservationId} refused: overlaps an approved reservation for {Venue}.", reservation.Id, venue.Name);
                return BookingResult.Fail(BookingError.Conflict, $"{venue.Name} already has an approved reservation that overlaps this request.");
            }

            reservation.Status = ReservationStatus.Approved;
            reservation.StatusChangedAt = UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Reservation {ReservationId} approved for {Venue}.", reservation.Id, venue.Name);
            return BookingResult.Success(reservation);
        }, cancellationToken);
    }

    // ------------------------------------------------------------------ reject

    public async Task<BookingResult> RejectAsync(int reservationId, CancellationToken cancellationToken = default)
    {
        return await InReservationLockAsync(reservationId, async (reservation, venue) =>
        {
            if (reservation.Status != ReservationStatus.Pending)
            {
                return BookingResult.Fail(BookingError.InvalidState, $"Only pending requests can be rejected (this one is {reservation.Status}).");
            }

            reservation.Status = ReservationStatus.Rejected;
            reservation.StatusChangedAt = UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Reservation {ReservationId} rejected for {Venue}.", reservation.Id, venue.Name);
            return BookingResult.Success(reservation);
        }, cancellationToken);
    }

    // ------------------------------------------------------------------ cancel

    public async Task<BookingResult> CancelAsync(int reservationId, string userId, CancellationToken cancellationToken = default)
    {
        return await InReservationLockAsync(reservationId, async (reservation, venue) =>
        {
            if (reservation.UserId != userId)
            {
                return BookingResult.Fail(BookingError.Forbidden, "You can only cancel your own reservations.");
            }

            if (reservation.Status is not (ReservationStatus.Pending or ReservationStatus.Approved))
            {
                return BookingResult.Fail(BookingError.InvalidState, $"This reservation is already {reservation.Status.ToString().ToLowerInvariant()}.");
            }

            if (UtcNow > reservation.StartTime - BookingRules.CancellationNotice)
            {
                return BookingResult.Fail(BookingError.TooLateToCancel,
                    $"Reservations can only be cancelled at least {BookingRules.CancellationNotice.TotalHours:0} hours before the event. Please contact Student Life.");
            }

            reservation.Status = ReservationStatus.Cancelled;
            reservation.StatusChangedAt = UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Reservation {ReservationId} for {Venue} cancelled by its owner.", reservation.Id, venue.Name);
            return BookingResult.Success(reservation);
        }, cancellationToken);
    }

    // ----------------------------------------------------------------- queries

    public Task<Reservation?> GetByIdAsync(int reservationId, CancellationToken cancellationToken = default) =>
        _db.Reservations
            .AsNoTracking()
            .Include(r => r.Venue)
            .Include(r => r.User)
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

    public async Task<IReadOnlyList<Reservation>> GetForUserAsync(string userId, CancellationToken cancellationToken = default) =>
        await _db.Reservations
            .AsNoTracking()
            .Include(r => r.Venue)
            .Where(r => r.UserId == userId)
            .OrderBy(r => r.StartTime)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Reservation>> GetInRangeAsync(
        DateTime from,
        DateTime to,
        int? venueId = null,
        ReservationStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var fromUtc = ToUtc(from);
        var toUtc = ToUtc(to);

        var query = _db.Reservations
            .AsNoTracking()
            .Include(r => r.Venue)
            .Include(r => r.User)
            .Where(r => r.StartTime < toUtc && fromUtc < r.EndTime);

        if (venueId is not null)
        {
            query = query.Where(r => r.VenueId == venueId);
        }

        if (status is not null)
        {
            query = query.Where(r => r.Status == status);
        }

        return await query.OrderBy(r => r.StartTime).ToListAsync(cancellationToken);
    }

    // ----------------------------------------------------------------- helpers

    /// <summary>
    /// The conflict rule (FR-4): is there an Approved reservation for this venue
    /// whose time range overlaps [start, end)? Same condition as <see cref="BookingRules.Overlaps"/>.
    /// </summary>
    private Task<bool> HasApprovedOverlapAsync(int venueId, DateTime start, DateTime end, int? excludeReservationId, CancellationToken cancellationToken) =>
        _db.Reservations.AnyAsync(r =>
            r.VenueId == venueId
            && r.Status == ReservationStatus.Approved
            && r.Id != excludeReservationId
            && r.StartTime < end
            && start < r.EndTime,
            cancellationToken);

    /// <summary>Finds the reservation's venue, locks it, then re-reads the reservation inside the lock.</summary>
    private async Task<BookingResult> InReservationLockAsync(
        int reservationId,
        Func<Reservation, Venue, Task<BookingResult>> work,
        CancellationToken cancellationToken)
    {
        var venueId = await _db.Reservations
            .Where(r => r.Id == reservationId)
            .Select(r => (int?)r.VenueId)
            .FirstOrDefaultAsync(cancellationToken);

        if (venueId is null)
        {
            return BookingResult.Fail(BookingError.NotFound, $"Reservation {reservationId} was not found.");
        }

        return await InVenueLockAsync(venueId.Value, async venue =>
        {
            // Read again after taking the lock, so the status is the latest committed one.
            var reservation = await _db.Reservations.FirstAsync(r => r.Id == reservationId, cancellationToken);
            return await work(reservation, venue);
        }, cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="work"/> in a transaction that holds an exclusive lock on
    /// the venue's row. Commits only when the work succeeded; otherwise rolls back.
    /// </summary>
    private async Task<BookingResult> InVenueLockAsync(
        int venueId,
        Func<Venue, Task<BookingResult>> work,
        CancellationToken cancellationToken)
    {
        // The execution strategy lets this also work if connection resiliency
        // (EnableRetryOnFailure, common on Azure SQL) is turned on later.
        var strategy = _db.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            // This UPDATE is the lock: concurrent bookings for the same venue wait here.
            var locked = await _db.Venues
                .Where(v => v.Id == venueId)
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.BookingVersion, v => v.BookingVersion + 1), cancellationToken);

            if (locked == 0)
            {
                return BookingResult.Fail(BookingError.NotFound, $"Venue {venueId} was not found.");
            }

            var venue = await _db.Venues.AsNoTracking().FirstAsync(v => v.Id == venueId, cancellationToken);
            var result = await work(venue);

            if (result.Succeeded)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return result;
        });
    }

    /// <summary>The API works in UTC. A time without a zone is taken as UTC.</summary>
    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
