using CTMaster.Api.Data;
using CTMaster.Api.Models;
using CTMaster.Api.Models.Dtos;
using CTMaster.Api.Models.Requests;
using Microsoft.EntityFrameworkCore;

namespace CTMaster.Api.Services;

/// <summary>Venue and category queries, so controllers never use the DbContext directly.</summary>
public interface IVenueService
{
    Task<IReadOnlyList<VenueDto>> SearchAsync(VenueSearchQuery query, CancellationToken cancellationToken = default);

    Task<VenueDto?> GetAsync(int id, bool includeInactive, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken cancellationToken = default);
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

    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
