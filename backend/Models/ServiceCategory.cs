using System.ComponentModel.DataAnnotations;

namespace FixoApi.Models;

/// <summary>A node in the service category tree. Services hang off any node.</summary>
public class ServiceCategory
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;

    /// <summary>Deepest allowed level; a top-level category is level 1.</summary>
    public const int MaxDepth = 5;

    [Key]
    public int Id { get; set; }

    [Required]
    [MaxLength(NameMaxLength)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(DescriptionMaxLength)]
    public string? Description { get; set; }

    /// <summary>
    /// Stable code given to a category the first time it is top-level (see <see cref="Enums.TradeCodes"/>).
    /// Never changes afterwards; null for categories that have only ever been children.
    /// </summary>
    [MaxLength(NameMaxLength)]
    public string? Code { get; set; }

    public int? ParentId { get; set; }
    public ServiceCategory? Parent { get; set; }
    public ICollection<ServiceCategory> Children { get; set; } = new List<ServiceCategory>();
    public ICollection<Service> Services { get; set; } = new List<Service>();

    public int SortOrder { get; set; }

    /// <summary>Off hides this category and everything under it from new jobs and rate setup.</summary>
    public bool IsActive { get; set; } = true;
}
