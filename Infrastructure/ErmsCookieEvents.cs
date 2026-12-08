using System.Security.Claims;
using Erms.Services.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Erms.Infrastructure;

/// <summary>
/// Main-cookie events:
/// - ValidatePrincipal re-checks the Users row on every request (cached briefly): a deactivated
///   account, a rotated SecurityStamp or a pending forced password change ends the session at once;
///   a changed role / employee type / name refreshes the cookie's claims.
/// - Access denied returns a real 403 (rendered by the status-code page), never a redirect.
/// - /api requests get 401/403 instead of a login redirect.
/// </summary>
public sealed class ErmsCookieEvents(IUserSessionStore sessions, ILogger<ErmsCookieEvents> logger) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        if (!int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            await RejectAsync(context);
            return;
        }

        var state = await sessions.GetAsync(userId, context.HttpContext.RequestAborted);
        if (state is null
            || !state.IsActive
            || state.MustChangePassword
            || state.SecurityStamp != principal!.FindFirstValue(ErmsClaims.SecurityStamp))
        {
            logger.LogInformation("Session for user {UserId} ended (account changed or deactivated)", userId);
            await RejectAsync(context);
            return;
        }

        if (ClaimsFactory.IsStale(principal, state))
        {
            context.ReplacePrincipal(ClaimsFactory.Create(state, context.Scheme.Name));
            context.ShouldRenew = true;
        }
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (IsApiRequest(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        return base.RedirectToLogin(context);
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    internal static bool IsApiRequest(HttpRequest request) =>
        request.Path.StartsWithSegments("/api")
        || string.Equals(request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.Ordinal);

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(context.Scheme.Name);
    }
}
