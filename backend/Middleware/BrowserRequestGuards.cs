namespace FixoApi.Middleware;

/// <summary>
/// WEB-04: an unsafe request that carries the admin session cookie must also carry
/// <see cref="HeaderName"/>. A cross-site page cannot add a custom header without a CORS
/// preflight, which only the allowed origins pass. Bearer clients send no cookie.
/// </summary>
public sealed class CookieCsrfMiddleware(RequestDelegate next, string cookieName)
{
    public const string HeaderName = "X-Requested-With";

    public async Task InvokeAsync(HttpContext context)
    {
        var method = context.Request.Method;
        var safe = HttpMethods.IsGet(method) || HttpMethods.IsHead(method)
            || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method);

        if (!safe
            && context.Request.Cookies.ContainsKey(cookieName)
            && !context.Request.Headers.ContainsKey(HeaderName))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                code = "missing_request_header",
                message = "This request was refused. Reload the page and try again.",
            });
            return;
        }

        await next(context);
    }
}

/// <summary>
/// WEB-10: browsers always send Origin on WebSocket and cross-origin hub requests, and CORS does
/// not apply to WebSockets, so hubs check it here. Native clients send no Origin.
/// </summary>
public sealed class HubOriginMiddleware(RequestDelegate next, string[] allowedOrigins)
{
    private readonly HashSet<string> _allowed =
        new(allowedOrigins.Select(o => o.TrimEnd('/')), StringComparer.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var origin = request.Headers.Origin.ToString();

        if (request.Path.StartsWithSegments("/hubs")
            && origin.Length > 0
            && !_allowed.Contains(origin)
            && !string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next(context);
    }
}
