using System.ComponentModel.DataAnnotations;

namespace FixoApi.Models;

/// <summary>A top-level service category. Services hang off it directly.</summary>
public class ServiceCategory
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;

    /// <summary>The catalogue is two levels: category, then service.</summary>
    public const int MaxDepth = 1;

    [Key]
    public int Id { get; set; }

    [Required]
    [MaxLength(NameMaxLength)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(DescriptionMaxLength)]
    public string? Description { get; set; }

    /// <summary>
    /// Stable code given to a category (see <see cref="Enums.TradeCodes"/>). Never changes afterwards.
    /// </summary>
    [MaxLength(NameMaxLength)]
    public string? Code { get; set; }

    /// <summary>Kept for the existing table shape; always null — categories have no parents.</summary>
    public int? ParentId { get; set; }
    public ServiceCategory? Parent { get; set; }
    public ICollection<ServiceCategory> Children { get; set; } = new List<ServiceCategory>();
    public ICollection<Service> Services { get; set; } = new List<Service>();

    public int SortOrder { get; set; }

    /// <summary>Off hides this category's services from new jobs and rate setup.</summary>
    public bool IsActive { get; set; } = true;
}
