using System.ComponentModel.DataAnnotations;
using FixoApi.Enums;

namespace FixoApi.Models;

public class Service
{
    [Key]
    public int Id { get; set; }

    [Required]
    public string Name { get; set; } = string.Empty;

    public int CategoryId { get; set; }
    public ServiceCategory? Category { get; set; }

    public bool RequiresLicence { get; set; } = false;
    public string? LicenceBoard { get; set; }

    /// <summary>13b D2: when set, the service is meant to need approved insurance. Stored now, enforced later.</summary>
    public bool RequiresInsurance { get; set; } = false;

    /// <summary>
    /// Extra credential types, besides the licence and insurance above, that must be approved for this
    /// service before a tradie is offered it. Comma-separated <see cref="CredentialType"/> names (only
    /// Certification and Other are accepted). Null or empty means none.
    /// </summary>
    public string? RequiredCredentialTypes { get; set; }
}
