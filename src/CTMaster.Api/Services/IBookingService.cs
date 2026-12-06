using CTMaster.Api.Models;
using CTMaster.Api.Models.Requests;

namespace CTMaster.Api.Services;

/// <summary>
/// Business rules for reservations. Controllers depend on this interface
/// (registered in Program.cs), never on the DbContext directly.
/// </summary>
public interface IBookingService
{
    /// <summary>
    /// FR-3 / FR-4: creates a Pending request. Refused with <see cref="BookingError.Conflict"/>
    /// when it overlaps an Approved reservation of the same venue.
    /// </summary>
    Task<BookingResult> CreateAsync(string userId, ReservationRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// FR-8 / FR-4: approves a Pending request. The conflict check runs again here,
    /// because another request for the same slot may have been approved in the meantime.
    /// </summary>
    Task<BookingResult> ApproveAsync(int reservationId, CancellationToken cancellationToken = default);

    /// <summary>FR-8: rejects a Pending request.</summary>
    Task<BookingResult> RejectAsync(int reservationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// FR-5: the owner cancels a Pending or Approved reservation, at the latest
    /// <see cref="BookingRules.CancellationNotice"/> (48 h) before it starts.
    /// </summary>
    Task<BookingResult> CancelAsync(int reservationId, string userId, CancellationToken cancellationToken = default);

    /// <summary>One reservation with its venue and user, or null.</summary>
    Task<Reservation?> GetByIdAsync(int reservationId, CancellationToken cancellationToken = default);

    /// <summary>FR-6: the user's reservations, soonest first.</summary>
    Task<IReadOnlyList<Reservation>> GetForUserAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// FR-9 and availability: reservations that touch the [from, to) range,
    /// optionally for one venue and/or one status.
    /// </summary>
    Task<IReadOnlyList<Reservation>> GetInRangeAsync(
        DateTime from,
        DateTime to,
        int? venueId = null,
        ReservationStatus? status = null,
        CancellationToken cancellationToken = default);
}
