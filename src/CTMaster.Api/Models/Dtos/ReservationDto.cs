using CTMaster.Api.Services;

namespace CTMaster.Api.Models.Dtos;

/// <summary>
/// A reservation as the API returns it. Times are UTC (serialized with a "Z").
/// <see cref="CanCancel"/> tells the MVC app whether to show the Cancel button (FR-5).
/// </summary>
public sealed record ReservationDto(
    int Id,
    int VenueId,
    string VenueName,
    string UserId,
    string? UserFullName,
    string Title,
    string? Notes,
    DateTime StartTime,
    DateTime EndTime,
    ReservationStatus Status,
    DateTime CreatedAt,
    DateTime? StatusChangedAt,
    bool CanCancel)
{
    public static ReservationDto From(Reservation r, DateTime utcNow) => new(
        r.Id,
        r.VenueId,
        r.Venue?.Name ?? string.Empty,
        r.UserId,
        r.User?.FullName,
        r.Title,
        r.Notes,
        AsUtc(r.StartTime),
        AsUtc(r.EndTime),
        r.Status,
        AsUtc(r.CreatedAt),
        r.StatusChangedAt is null ? null : AsUtc(r.StatusChangedAt.Value),
        CanCancel: r.Status is ReservationStatus.Pending or ReservationStatus.Approved
                   && utcNow <= r.StartTime - BookingRules.CancellationNotice);

    // SQL Server gives back DateTimeKind.Unspecified; the values are stored as UTC.
    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
