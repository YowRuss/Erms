using System.Security.Claims;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Erms.Controllers;

/// <summary>Module 1: sign-in, forced/voluntary password change, recovery, sign-out.</summary>
[AllowAnonymous]
public sealed class AccountController(
    IAuthService auth,
    ILoginThrottle throttle,
    IPasswordResetService resets,
    IOptions<AppOptions> appOptions,
    ILogger<AccountController> logger) : Controller
{
    public const string InactiveMessage = "Account deactivated by HR. Contact HR.";

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToDashboard(User.GetRoleId());
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
    {
        var clientIp = HttpContext.GetClientIp();

        // Throttle first: once the window holds the maximum failures, refuse without checking credentials.
        var decision = throttle.Check(clientIp);
        if (!decision.Allowed)
        {
            logger.LogWarning("Login throttled for {ClientIp}; retry in {Seconds}s", clientIp, decision.RetryAfterSeconds);
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            Response.Headers.RetryAfter = decision.RetryAfterSeconds.ToString();
            ModelState.Clear();
            model.Password = string.Empty;
            ViewData["RetryAfterSeconds"] = decision.RetryAfterSeconds;
            return View(model);
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await auth.AuthenticateAsync(model.Login, model.Password, ct);
        switch (result.Outcome)
        {
            case LoginOutcome.Inactive:
                throttle.RegisterFailure(clientIp);
                ModelState.AddModelError(string.Empty, InactiveMessage);
                model.Password = string.Empty;
                return View(model);

            case LoginOutcome.InvalidCredentials:
                throttle.RegisterFailure(clientIp);
                logger.LogInformation("Failed login for '{Login}' from {ClientIp}", model.Login, clientIp);
                ModelState.AddModelError(string.Empty, "Invalid username/e-mail or password.");
                model.Password = string.Empty;
                return View(model);

            case LoginOutcome.MustChangePassword:
                throttle.Reset(clientIp);
                await HttpContext.SignOutAsync(AuthSchemes.Main);
                await HttpContext.SignInAsync(
                    AuthSchemes.PendingPasswordChange,
                    ClaimsFactory.CreatePending(result.User!.Id),
                    new AuthenticationProperties { IsPersistent = false });
                return RedirectToAction(nameof(ChangePassword));

            default:
                throttle.Reset(clientIp);
                await SignInMainAsync(result.User!);
                logger.LogInformation("User {UserId} signed in from {ClientIp}", result.User!.Id, clientIp);
                return !string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl)
                    ? LocalRedirect(model.ReturnUrl)
                    : RedirectToDashboard(result.User.RoleId);
        }
    }

    [HttpGet]
    public async Task<IActionResult> ChangePassword()
    {
        var (userId, forced) = await ResolvePasswordChangeUserAsync();
        if (userId is null)
        {
            return RedirectToAction(nameof(Login));
        }

        return View(new ChangePasswordViewModel { IsForced = forced });
    }

    [HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model, CancellationToken ct)
    {
        var (userId, forced) = await ResolvePasswordChangeUserAsync();
        if (userId is null)
        {
            return RedirectToAction(nameof(Login));
        }

        model.IsForced = forced;
        if (!forced && string.IsNullOrEmpty(model.CurrentPassword))
        {
            ModelState.AddModelError(nameof(model.CurrentPassword), "Enter your current password.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await auth.ChangePasswordAsync(userId.Value, model.CurrentPassword, model.NewPassword, requireCurrentPassword: !forced, ct);
        if (!result.Succeeded)
        {
            ModelState.AddServiceErrors(result);
            return View(model);
        }

        await HttpContext.SignOutAsync(AuthSchemes.PendingPasswordChange);
        await SignInMainAsync(result.Value!); // new SecurityStamp: other sessions are now invalid
        TempData["Success"] = result.Message;
        return RedirectToDashboard(result.Value!.RoleId);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(AuthSchemes.Main);
        await HttpContext.SignOutAsync(AuthSchemes.PendingPasswordChange);
        TempData["Info"] = "You have been signed out.";
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult ForgotPassword() => View(new ForgotPasswordViewModel());

    [HttpPost]
    [EnableRateLimiting(ServiceRegistration.PasswordResetRateLimit)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        await resets.RequestResetAsync(
            model.Login,
            token => BuildAbsoluteUrl(Url.Action(nameof(ResetPassword), "Account", new { token })!),
            HttpContext.GetClientIp(),
            ct);

        // Same response whether or not the account exists.
        return RedirectToAction(nameof(ForgotPasswordConfirmation));
    }

    [HttpGet]
    public IActionResult ForgotPasswordConfirmation() => View();

    [HttpGet]
    public async Task<IActionResult> ResetPassword(string? token, CancellationToken ct)
    {
        var valid = await resets.IsTokenValidAsync(token, ct);
        return View(new ResetPasswordViewModel { Token = token ?? string.Empty, IsTokenValid = valid });
    }

    [HttpPost]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            model.IsTokenValid = await resets.IsTokenValidAsync(model.Token, ct);
            return View(model);
        }

        var result = await resets.ResetPasswordAsync(model.Token, model.NewPassword, ct);
        if (!result.Succeeded)
        {
            model.IsTokenValid = result.Errors.Any(e => e.Field.Length > 0); // field errors mean the link itself was fine
            ModelState.AddServiceErrors(result);
            return View(model);
        }

        await HttpContext.SignOutAsync(AuthSchemes.Main);
        await HttpContext.SignOutAsync(AuthSchemes.PendingPasswordChange);
        TempData["Success"] = result.Message;
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult AccessDenied() => StatusCode(StatusCodes.Status403Forbidden);

    // ------------------------------------------------------------------ helpers

    private async Task SignInMainAsync(UserSessionState user)
    {
        await HttpContext.SignInAsync(
            AuthSchemes.Main,
            ClaimsFactory.Create(user, AuthSchemes.Main),
            new AuthenticationProperties { IsPersistent = false, AllowRefresh = true });
    }

    /// <summary>The pending (forced-change) cookie wins; otherwise a signed-in user changes voluntarily.</summary>
    private async Task<(int? UserId, bool Forced)> ResolvePasswordChangeUserAsync()
    {
        var pending = await HttpContext.AuthenticateAsync(AuthSchemes.PendingPasswordChange);
        if (pending.Succeeded && int.TryParse(pending.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var pendingId))
        {
            return (pendingId, true);
        }

        var main = await HttpContext.AuthenticateAsync(AuthSchemes.Main);
        if (main.Succeeded && int.TryParse(main.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return (userId, false);
        }

        return (null, false);
    }

    private IActionResult RedirectToDashboard(int roleId) =>
        roleId == RoleIds.Employee
            ? RedirectToAction("Employee", "Dashboard")
            : RedirectToAction("Hr", "Dashboard");

    private string BuildAbsoluteUrl(string relativeUrl)
    {
        // Url.Action already includes any PathBase, so only the origin is prefixed.
        var configured = appOptions.Value.PublicBaseUrl;
        var baseUrl = string.IsNullOrWhiteSpace(configured)
            ? $"{Request.Scheme}://{Request.Host}"
            : configured.TrimEnd('/');
        return baseUrl + (relativeUrl.StartsWith('/') ? relativeUrl : "/" + relativeUrl);
    }
}
