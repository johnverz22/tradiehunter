using FixoApi.DTOs;
using FixoApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace FixoApi.Controllers;

/// <summary>Service category tree and service CRUD.</summary>
public partial class AdminController
{
    [HttpGet("service-categories")]
    [ProducesResponseType<List<AdminCategoryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetServiceCategories() => Ok(await _admin.GetCategoryTreeAsync());

    [HttpPost("service-categories")]
    public Task<IActionResult> CreateServiceCategory([FromBody] SaveCategoryRequest request) =>
        CatalogChange(async () => Ok(await _admin.CreateCategoryAsync(request, CurrentUserId)));

    [HttpPut("service-categories/{id:int}")]
    public Task<IActionResult> UpdateServiceCategory(int id, [FromBody] SaveCategoryRequest request) =>
        CatalogChange(async () => await _admin.UpdateCategoryAsync(id, request, CurrentUserId) is { } updated
            ? Ok(updated)
            : NotFound(new { message = "Category not found." }));

    [HttpDelete("service-categories/{id:int}")]
    public Task<IActionResult> DeleteServiceCategory(int id) =>
        CatalogChange(async () => await _admin.DeleteCategoryAsync(id, CurrentUserId)
            ? NoContent()
            : NotFound(new { message = "Category not found." }));

    [HttpPost("services")]
    public Task<IActionResult> CreateService([FromBody] SaveServiceRequest request) =>
        CatalogChange(async () => Ok(await _admin.CreateServiceAsync(request, CurrentUserId)));

    [HttpPut("services/{id:int}")]
    public Task<IActionResult> UpdateService(int id, [FromBody] SaveServiceRequest request) =>
        CatalogChange(async () => await _admin.UpdateServiceAsync(id, request, CurrentUserId) is { } updated
            ? Ok(updated)
            : NotFound(new { message = "Service not found." }));

    [HttpDelete("services/{id:int}")]
    public Task<IActionResult> DeleteService(int id) =>
        CatalogChange(async () => await _admin.DeleteServiceAsync(id, CurrentUserId)
            ? NoContent()
            : NotFound(new { message = "Service not found." }));

    private async Task<IActionResult> CatalogChange(Func<Task<IActionResult>> change)
    {
        try
        {
            return await change();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (CatalogConflictException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }
}
