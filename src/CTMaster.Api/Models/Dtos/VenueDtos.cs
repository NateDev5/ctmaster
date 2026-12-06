namespace CTMaster.Api.Models.Dtos;

/// <summary>A venue as the API returns it (no navigation loops, category name included).</summary>
public sealed record VenueDto(
    int Id,
    string Name,
    string? Description,
    string Location,
    int Capacity,
    bool IsActive,
    int CategoryId,
    string CategoryName)
{
    public static VenueDto From(Venue venue) => new(
        venue.Id,
        venue.Name,
        venue.Description,
        venue.Location,
        venue.Capacity,
        venue.IsActive,
        venue.CategoryId,
        venue.Category?.Name ?? string.Empty);
}

public sealed record CategoryDto(int Id, string Name, string? Description, int VenueCount);

/// <summary>
/// A taken time slot of a venue, without who booked it, so any member can
/// see when a venue is free before sending a request.
/// </summary>
public sealed record BusySlotDto(DateTime StartTime, DateTime EndTime, ReservationStatus Status);
