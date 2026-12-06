using CTMaster.Api.Models.Dtos;
using CTMaster.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CTMaster.Api.Controllers;

/// <summary>The venue categories, for the search filter and the admin venue form.</summary>
[ApiController]
[Route("api/categories")]
[Authorize]
public class CategoriesController : ControllerBase
{
    private readonly IVenueService _venues;

    public CategoriesController(IVenueService venues)
    {
        _venues = venues;
    }

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<CategoryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        Ok(await _venues.GetCategoriesAsync(cancellationToken));
}
