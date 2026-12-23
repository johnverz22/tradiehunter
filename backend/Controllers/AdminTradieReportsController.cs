using System.Security.Claims;
using FixoApi.Data;
using FixoApi.DTOs;
using FixoApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Controllers;

/// <summary>P14 (R4.3): homeowner reports, staff only.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = "RequireStaffRole")]
public class AdminTradieReportsController : ControllerBase
{
    private readonly FixoDbContext _db;
    private readonly IAuditLogService _audit;

    public AdminTradieReportsController(FixoDbContext db, IAuditLogService audit)
    {
        _db = db;
        _audit = audit;
    }

    [HttpGet("users/{id}/reports")]
    public async Task<IActionResult> List(string id, CancellationToken ct)
    {
        var rows = await (
            from r in _db.TradieReports.AsNoTracking()
            where r.TradieId == id
            join j in _db.Jobs on r.JobId equals j.Id
            orderby r.CreatedAtUtc descending
            select new TradieReportDto
            {
                Id = r.Id, JobId = r.JobId, JobTitle = j.Title, Type = r.Type.ToString(), Text = r.Text,
                CreatedAtUtc = r.CreatedAtUtc, ReviewedAtUtc = r.ReviewedAtUtc, ReviewedById = r.ReviewedById,
                WarningId = _db.UserWarnings.Where(w => w.ReportId == r.Id).Select(w => (int?)w.Id).FirstOrDefault(),
            }).ToListAsync(ct);
        return Ok(rows);
    }

    /// <summary>Mark reviewed with no action. A repeat keeps the first reviewer.</summary>
    [HttpPost("reports/{id:int}/review")]
    public async Task<IActionResult> Review(int id, CancellationToken ct)
    {
        var report = await _db.TradieReports.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (report == null) return NotFound();
        if (report.ReviewedAtUtc == null)
        {
            var staffId = User.FindFirstValue("sub")
                ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
            report.ReviewedAtUtc = DateTime.UtcNow;
            report.ReviewedById = staffId;
            await _db.SaveChangesAsync(ct);
            await _audit.LogAsync(staffId, "tradie_report.review", "TradieReport", null,
                null, new { reportId = id }, ct: ct);
        }
        return NoContent();
    }
}
