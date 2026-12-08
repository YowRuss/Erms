using Microsoft.AspNetCore.Authentication;

namespace Erms.Infrastructure;

/// <summary>
/// While the pending-password-change cookie is valid, every route except Change Password,
/// Logout and the error pages is blocked: page requests are redirected, API/POST calls get 403.
/// </summary>
public sealed class ForcePasswordChangeMiddleware(RequestDelegate next)
{
    private static readonly PathString[] AllowedPaths =
    [
        "/Account/ChangePassword",
        "/Account/Logout",
        "/Error",
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Cookies.ContainsKey(AuthSchemes.PendingCookieName) && !IsAllowed(context.Request.Path))
        {
            var pending = await context.AuthenticateAsync(AuthSchemes.PendingPasswordChange);
            if (pending.Succeeded)
            {
                if (HttpMethods.IsGet(context.Request.Method) && !ErmsCookieEvents.IsApiRequest(context.Request))
                {
                    context.Response.Redirect("/Account/ChangePassword");
                }
                else
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                }

                return;
            }
        }

        await next(context);
    }

    private static bool IsAllowed(PathString path) =>
        AllowedPaths.Any(allowed => path.StartsWithSegments(allowed, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Cache-Control: no-cache, no-store, max-age=0, must-revalidate on every authenticated response,
/// so the Back button cannot show HR data after logout.
/// </summary>
public sealed class NoCacheForAuthenticatedMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(static state =>
        {
            var ctx = (HttpContext)state;
            if (ctx.User.Identity?.IsAuthenticated == true || ctx.Request.Cookies.ContainsKey(AuthSchemes.PendingCookieName))
            {
                var headers = ctx.Response.Headers;
                headers.CacheControl = "no-cache, no-store, max-age=0, must-revalidate";
                headers.Pragma = "no-cache";
                headers.Expires = "0";
            }

            return Task.CompletedTask;
        }, context);

        return next(context);
    }
}

/// <summary>Baseline security headers for every response.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        // Reset tokens live in the URL; never leak them to third-party hosts (CDN, fonts).
        headers["Referrer-Policy"] = "same-origin";
        return next(context);
    }
}
