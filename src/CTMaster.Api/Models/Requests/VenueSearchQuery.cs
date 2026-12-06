using System.ComponentModel.DataAnnotations;

namespace CTMaster.Api.Models.Requests;

/// <summary>
/// FR-2 venue search: by name, by category, and/or free during a time range.
/// All filters are optional and combine with AND.
/// </summary>
public class VenueSearchQuery : IValidatableObject
{
    /// <summary>Part of the venue name (case-insensitive with the default SQL Server collation).</summary>
    [StringLength(100)]
    public string? Search { get; set; }

    public int? CategoryId { get; set; }

    /// <summary>Only venues with no approved reservation overlapping [FreeFrom, FreeTo). UTC.</summary>
    public DateTime? FreeFrom { get; set; }

    public DateTime? FreeTo { get; set; }

    /// <summary>Admins only: include deactivated venues.</summary>
    public bool IncludeInactive { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FreeFrom is null != FreeTo is null)
        {
            yield return new ValidationResult(
                "Give both freeFrom and freeTo to search by free time.",
                [nameof(FreeFrom), nameof(FreeTo)]);
        }
        else if (FreeFrom is not null && FreeTo <= FreeFrom)
        {
            yield return new ValidationResult("freeTo must be after freeFrom.", [nameof(FreeTo)]);
        }
    }
}
