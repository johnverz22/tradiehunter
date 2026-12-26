using Microsoft.EntityFrameworkCore;

namespace FixoApi.Middleware;

/// <summary>Turns a lost optimistic-concurrency race into 409 instead of 500 (BE-14).</summary>
public sealed class ConcurrencyConflictMiddleware(RequestDelegate next, ILogger<ConcurrencyConflictMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DbUpdateConcurrencyException ex) when (!context.Response.HasStarted)
        {
            logger.LogWarning(ex, "Concurrent update on {Method} {Path}.", context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(new
            {
                code = "concurrent_update",
                message = "This was changed at the same time by someone else. Refresh and try again.",
            });
        }
    }
}
