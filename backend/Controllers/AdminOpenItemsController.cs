using FixoApi.DTOs;
using FixoApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Threading;
using System.Threading.Tasks;

namespace FixoApi.Controllers;

/// <summary>W7.3: <c>GET /api/admin/open-items</c>, the counts behind the mode-aware admin menu.</summary>
[ApiController]
[Route("api/admin/open-items")]
[Authorize(Policy = "RequireStaffRole")]
public class AdminOpenItemsController : ControllerBase
{
    private readonly IAdminOpenItemsService _items;

    public AdminOpenItemsController(IAdminOpenItemsService items) => _items = items;

    [HttpGet]
    [ProducesResponseType<AdminOpenItemsDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct) => Ok(await _items.GetAsync(ct));
}
