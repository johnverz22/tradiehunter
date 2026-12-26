using FixoApi.Middleware;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace FixoApi.Tests;

public class BrowserRequestGuardsTests
{
    private static DefaultHttpContext Request(string method, string path = "/api/x")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("api.example.test");
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        return context;
    }

    [Theory]
    [InlineData("POST", true, false, 403)]
    [InlineData("PUT", true, false, 403)]
    [InlineData("DELETE", true, false, 403)]
    [InlineData("POST", true, true, 200)]
    [InlineData("GET", true, false, 200)]
    [InlineData("POST", false, false, 200)]
    public async Task CookieRequests_NeedTheHeaderWhenUnsafe(string method, bool cookie, bool header, int expected)
    {
        var context = Request(method);
        if (cookie) context.Request.Headers.Cookie = "th-admin=abc";
        if (header) context.Request.Headers[CookieCsrfMiddleware.HeaderName] = "XMLHttpRequest";

        await new CookieCsrfMiddleware(_ => Task.CompletedTask, "th-admin").InvokeAsync(context);

        Assert.Equal(expected, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("/hubs/jobs", "", 200)]
    [InlineData("/hubs/jobs", "https://admin.example.test", 200)]
    [InlineData("/hubs/jobs", "https://api.example.test", 200)]
    [InlineData("/hubs/jobs", "https://evil.example.test", 403)]
    [InlineData("/hubs/chat/negotiate", "null", 403)]
    [InlineData("/api/jobs", "https://evil.example.test", 200)] // CORS covers REST
    public async Task Hubs_AcceptOnlyListedOrigins(string path, string origin, int expected)
    {
        var context = Request("GET", path);
        if (origin.Length > 0) context.Request.Headers.Origin = origin;

        await new HubOriginMiddleware(_ => Task.CompletedTask, ["https://admin.example.test/"])
            .InvokeAsync(context);

        Assert.Equal(expected, context.Response.StatusCode);
    }
}
