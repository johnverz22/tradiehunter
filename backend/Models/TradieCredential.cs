using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using FixoApi.Enums;

namespace FixoApi.Models;

public class TradieCredential
{
    [Key]
    public int Id { get; set; }

    public int TradieProfileId { get; set; }

    [ForeignKey("TradieProfileId")]
    public TradieProfile TradieProfile { get; set; } = null!;

    public CredentialType Type { get; set; }
    
    /// <summary>P14: null when the tradie declared the credential without a file.</summary>
    public string? FileKey { get; set; }
    
    [Required(AllowEmptyStrings = true)]
    public string OriginalFileName { get; set; } = string.Empty;
    
    public CredentialStatus Status { get; set; } = CredentialStatus.Pending;

    public string? ReviewedById { get; set; }

    [ForeignKey("ReviewedById")]
    public ApplicationUser? ReviewedBy { get; set; }

    public DateTime? ReviewedAtUtc { get; set; }
    
    public string? RejectReason { get; set; }

    /// <summary>When the tradie uploaded it. Existing rows get the migration time.</summary>
    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// The service this credential is for. Only License, Insurance and Certification can be linked;
    /// Identity and Other stay null. Null on licences uploaded before the link existed: those still
    /// count by board (see <see cref="FixoApi.Services.LicenceRules.LegacyFallbackEnabled"/>).
    /// </summary>
    public int? ServiceId { get; set; }

    [ForeignKey("ServiceId")]
    public Service? Service { get; set; }

    /// <summary>Licences only (13b A1): issuing board, upper case, e.g. EWRB or PGDB.</summary>
    public string? LicenceBoard { get; set; }
    public string? LicenceClass { get; set; }
    public string? LicenceNumber { get; set; }

    /// <summary>Licences only: the instant the licence stops counting (end of expiry day).</summary>
    public DateTime? LicenceExpiresUtc { get; set; }

    /// <summary>A3: standard reason code chosen on rejection (see ApplicationReview.RejectCodes).</summary>
    public string? RejectReasonCode { get; set; }

    /// <summary>A6: 0 = none sent, 1 = 30-day reminder sent, 2 = 7-day reminder sent.</summary>
    public int ExpiryReminderStage { get; set; }

    /// <summary>A6: set once the tradie and staff were told the licence expired.</summary>
    public DateTime? ExpiredNoticeSentUtc { get; set; }
}
