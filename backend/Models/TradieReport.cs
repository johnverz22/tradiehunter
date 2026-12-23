using System.ComponentModel.DataAnnotations;
using FixoApi.Enums;

namespace FixoApi.Models;

/// <summary>P14 (SPECS §16): a homeowner's report about a tradie, at most one per job. Staff only.</summary>
public class TradieReport
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string TradieId { get; set; } = string.Empty;
    public string HomeownerId { get; set; } = string.Empty;
    public TradieReportType Type { get; set; }

    [MaxLength(1000)]
    public string Text { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAtUtc { get; set; }
    public string? ReviewedById { get; set; }
}
