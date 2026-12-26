using FixoApi.Services;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Authentication;

namespace FixoApi.Filters;

/// <summary>
/// P9-09: Restricts the Hangfire dashboard to Superadmin users in all environments. A browser only
/// has the admin cookie, which is not the default scheme, so it is authenticated here (BE-19).
/// </summary>
public class HangfireDashboardAuthorizationFilter : IDashboardAsyncAuthorizationFilter
{
    public async Task<bool> AuthorizeAsync(DashboardContext context)
    {
        var result = await context.GetHttpContext().AuthenticateAsync(StaffSession.Scheme);
        return result.Succeeded && result.Principal!.IsInRole("Superadmin");
    }
}
