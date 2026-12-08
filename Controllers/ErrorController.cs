using System.Diagnostics;
using Erms.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>Status-code pages (403, 404, 429, 500…). API paths get RFC 7807 problem JSON.</summary>
[AllowAnonymous]
[IgnoreAntiforgeryToken] // re-executed POSTs must still render the error page
[Route("Error")]
public sealed class ErrorController : Controller
{
    [Route("{statusCode:int}")]
    public IActionResult Index(int statusCode)
    {
        var reExecute = HttpContext.Features.Get<IStatusCodeReExecuteFeature>();
        var originalPath = reExecute?.OriginalPath ?? HttpContext.Features.Get<IExceptionHandlerPathFeature>()?.Path;

        if (statusCode is >= 400 and < 600)
        {
            Response.StatusCode = statusCode;
        }

        if (originalPath?.StartsWith("/api", StringComparison.OrdinalIgnoreCase) == true)
        {
            return Problem(statusCode: statusCode, title: Describe(statusCode).Title);
        }

        var (title, message) = Describe(statusCode);
        return View(new ErrorViewModel
        {
            StatusCode = statusCode,
            Title = title,
            Message = message,
            RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier,
        });
    }

    private static (string Title, string Message) Describe(int statusCode) => statusCode switch
    {
        400 => ("Bad request", "The request could not be understood. Please go back and try again."),
        401 => ("Sign in required", "Please sign in to continue."),
        403 => ("Access denied", "You do not have permission to open this page or record."),
        404 => ("Page not found", "The page or record you are looking for does not exist or was removed."),
        429 => ("Too many requests", "Too many attempts were made from your network. Please wait a moment and try again."),
        _ => ("Something went wrong", "An unexpected error occurred. If it keeps happening, contact the ERMS administrator."),
    };
}
