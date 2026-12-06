using CTMaster.Api.Models;

namespace CTMaster.Api.Services;

/// <summary>
/// Why a booking operation failed. Suggested HTTP mapping for the controllers:
/// NotFound → 404, Validation → 400, Conflict → 409, InvalidState → 409,
/// TooLateToCancel → 400, Forbidden → 403.
/// </summary>
public enum BookingError
{
    None = 0,
    NotFound,
    Validation,
    Conflict,
    InvalidState,
    TooLateToCancel,
    Forbidden
}

/// <summary>Outcome of a BookingService call: the reservation, or an error and a readable message.</summary>
public sealed record BookingResult(bool Succeeded, BookingError Error, string? Message, Reservation? Reservation)
{
    public static BookingResult Success(Reservation reservation) =>
        new(true, BookingError.None, null, reservation);

    public static BookingResult Fail(BookingError error, string message) =>
        new(false, error, message, null);
}
