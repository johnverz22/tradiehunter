using FixoApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FixoApi.Filters;

/// <summary>
/// Plan 17 P3.4: the action needs an emailed code accepted within the last few minutes
/// (<c>StaffSignIn:StepUpMinutes</c>). The web answers <c>step_up_required</c> by asking for one.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireRecentCodeAttribute : Attribute, IAuthorizationFilter
{
    public const string Code = "step_up_required";

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var config = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var user = context.HttpContext.User;

        // Without an admin cookie this is an API token, which staff have only in Development.
        var cookie = user.Identities.Any(i => i.AuthenticationType == StaffSession.Scheme);
        if (!cookie && StaffSession.AllowsApiTokens(config)) return;
        if (StaffSession.VerifiedRecently(user, StaffSession.StepUpWindow(config), DateTimeOffset.UtcNow)) return;

        context.Result = new ObjectResult(new { code = Code, message = "Confirm it is you with an emailed code." })
        {
            StatusCode = StatusCodes.Status403Forbidden,
        };
    }
}
