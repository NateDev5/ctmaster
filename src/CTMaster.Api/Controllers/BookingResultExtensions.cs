using CTMaster.Api.Models;
using CTMaster.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace CTMaster.Api.Controllers;

/// <summary>Turns a <see cref="BookingResult"/> into the HTTP response documented in BookingResult.cs.</summary>
public static class BookingResultExtensions
{
    public static IActionResult ToActionResult(
        this ControllerBase controller,
        BookingResult result,
        Func<Reservation, IActionResult> onSuccess)
    {
        if (result.Succeeded)
        {
            return onSuccess(result.Reservation!);
        }

        var (status, title) = result.Error switch
        {
            BookingError.NotFound => (StatusCodes.Status404NotFound, "Not found"),
            BookingError.Validation => (StatusCodes.Status400BadRequest, "Invalid request"),
            BookingError.Conflict => (StatusCodes.Status409Conflict, "Time slot already taken"),
            BookingError.InvalidState => (StatusCodes.Status409Conflict, "Not allowed in the current status"),
            BookingError.TooLateToCancel => (StatusCodes.Status400BadRequest, "Too late to cancel"),
            BookingError.Forbidden => (StatusCodes.Status403Forbidden, "Not your reservation"),
            _ => (StatusCodes.Status500InternalServerError, "Unexpected booking error")
        };

        return controller.Problem(detail: result.Message, statusCode: status, title: title);
    }

    /// <summary>
    /// BookingService returns the changed reservation without its venue and user
    /// loaded. On success, read it again so the response has the venue and user names.
    /// </summary>
    public static async Task<BookingResult> ReloadOnSuccessAsync(
        this IBookingService bookings,
        BookingResult result,
        CancellationToken cancellationToken)
    {
        if (!result.Succeeded)
        {
            return result;
        }

        var reloaded = await bookings.GetByIdAsync(result.Reservation!.Id, cancellationToken);
        return reloaded is null ? result : BookingResult.Success(reloaded);
    }
}
