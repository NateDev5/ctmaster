using CTMaster.Api.Data;
using CTMaster.Api.Models;
using CTMaster.Api.Models.Dtos;
using CTMaster.Api.Models.Requests;
using Microsoft.EntityFrameworkCore;

namespace CTMaster.Api.Services;

public enum VenueError
{
    None = 0,
    NotFound,
    DuplicateName,
    UnknownCategory
}

/// <summary>Outcome of an admin venue change: the saved venue, or an error and a readable message.</summary>
public sealed record VenueResult(bool Succeeded, VenueError Error, string? Message, VenueDto? Venue)
{
    public static VenueResult Success(VenueDto venue) => new(true, VenueError.None, null, venue);

    public static VenueResult Fail(VenueError error, string message) => new(false, error, message, null);
}

/// <summary>Venue and category queries and admin changes, so controllers never use the DbContext directly.</summary>
public interface IVenueService
{
    Task<IReadOnlyList<VenueDto>> SearchAsync(VenueSearchQuery query, CancellationToken cancellationToken = default);

    Task<VenueDto?> GetAsync(int id, bool includeInactive, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken cancellationToken = default);

    /// <summary>FR-7: adds a venue. Names are unique.</summary>
    Task<VenueResult> CreateAsync(VenueRequest request, CancellationToken cancellationToken = default);

    /// <summary>FR-7: edits a venue, including (de)activating it.</summary>
    Task<VenueResult> UpdateAsync(int id, VenueRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// FR-7: removes a venue from the catalogue. It is deactivated, not deleted, so its
    /// reservation history stays intact. Existing reservations are not changed.
    /// </summary>
    Task<VenueResult> DeactivateAsync(int id, CancellationToken cancellationToken = default);
}

public class VenueService : IVenueService
{
    private readonly ApplicationDbContext _db;

    public VenueService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<VenueDto>> SearchAsync(VenueSearchQuery query, CancellationToken cancellationToken = default)
    {
        var venues = _db.Venues.AsNoTracking().Include(v => v.Category).AsQueryable();

        if (!query.IncludeInactive)
        {
            venues = venues.Where(v => v.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            venues = venues.Where(v => v.Name.Contains(term));
        }

        if (query.CategoryId is not null)
        {
            venues = venues.Where(v => v.CategoryId == query.CategoryId);
        }

        if (query.FreeFrom is not null && query.FreeTo is not null)
        {
            var from = ToUtc(query.FreeFrom.Value);
            var to = ToUtc(query.FreeTo.Value);

            // Same overlap rule as BookingRules.Overlaps, written so EF can translate it.
            venues = venues.Where(v => !v.Reservations.Any(r =>
                r.Status == ReservationStatus.Approved && r.StartTime < to && from < r.EndTime));
        }

        var list = await venues.OrderBy(v => v.Name).ToListAsync(cancellationToken);
        return list.Select(VenueDto.From).ToList();
    }

    public async Task<VenueDto?> GetAsync(int id, bool includeInactive, CancellationToken cancellationToken = default)
    {
        var venue = await _db.Venues
            .AsNoTracking()
            .Include(v => v.Category)
            .FirstOrDefaultAsync(v => v.Id == id && (includeInactive || v.IsActive), cancellationToken);

        return venue is null ? null : VenueDto.From(venue);
    }

    public async Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken cancellationToken = default) =>
        await _db.Categories
            .AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.Name, c.Description, c.Venues.Count(v => v.IsActive)))
            .ToListAsync(cancellationToken);

    public async Task<VenueResult> CreateAsync(VenueRequest request, CancellationToken cancellationToken = default)
    {
        var venue = new Venue();
        var error = await ApplyAsync(venue, request, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        _db.Venues.Add(venue);
        await _db.SaveChangesAsync(cancellationToken);
        return VenueResult.Success(VenueDto.From(venue));
    }

    public async Task<VenueResult> UpdateAsync(int id, VenueRequest request, CancellationToken cancellationToken = default)
    {
        var venue = await _db.Venues.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
        if (venue is null)
        {
            return VenueResult.Fail(VenueError.NotFound, $"Venue {id} was not found.");
        }

        var error = await ApplyAsync(venue, request, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return VenueResult.Success(VenueDto.From(venue));
    }

    public async Task<VenueResult> DeactivateAsync(int id, CancellationToken cancellationToken = default)
    {
        var venue = await _db.Venues.Include(v => v.Category).FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
        if (venue is null)
        {
            return VenueResult.Fail(VenueError.NotFound, $"Venue {id} was not found.");
        }

        venue.IsActive = false;
        await _db.SaveChangesAsync(cancellationToken);
        return VenueResult.Success(VenueDto.From(venue));
    }

    /// <summary>Checks the category and the unique name, then copies the request onto the venue.</summary>
    private async Task<VenueResult?> ApplyAsync(Venue venue, VenueRequest request, CancellationToken cancellationToken)
    {
        var name = request.Name.Trim();

        var category = await _db.Categories.FirstOrDefaultAsync(c => c.Id == request.CategoryId, cancellationToken);
        if (category is null)
        {
            return VenueResult.Fail(VenueError.UnknownCategory, $"Category {request.CategoryId} does not exist.");
        }

        if (await _db.Venues.AnyAsync(v => v.Name == name && v.Id != venue.Id, cancellationToken))
        {
            return VenueResult.Fail(VenueError.DuplicateName, $"A venue named '{name}' already exists.");
        }

        venue.Name = name;
        venue.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        venue.Location = request.Location.Trim();
        venue.Capacity = request.Capacity;
        venue.Category = category;
        venue.CategoryId = category.Id;
        venue.IsActive = request.IsActive;
        return null;
    }

    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
