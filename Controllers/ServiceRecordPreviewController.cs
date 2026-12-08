using Erms.Infrastructure;
using Erms.Services.Staff;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Pictures and the download of a Service Record preview. The token is random and bound to the user who opened
/// the preview, so these routes need no employee id; the downloaded file is exactly the workbook that was previewed.
/// </summary>
[Authorize]
[Route("service-record-preview/{token}")]
public sealed class ServiceRecordPreviewController(IServiceRecordPreviewService previews) : Controller
{
    [HttpGet("media/{key}")]
    public IActionResult Media(string token, string key)
    {
        var entry = previews.Get(token, User.GetUserId() ?? 0);
        if (entry is null || !entry.Media.TryGetValue(key, out var media))
        {
            return NotFound();
        }

        return File(media.Content, media.ContentType);
    }

    /// <summary>The previewed workbook. If the preview expired, falls back to a fresh export (<paramref name="fallback"/>).</summary>
    [HttpGet("download")]
    public IActionResult Download(string token, string? fallback)
    {
        var entry = previews.Get(token, User.GetUserId() ?? 0);
        if (entry is null)
        {
            return fallback is not null && Url.IsLocalUrl(fallback) ? LocalRedirect(fallback) : NotFound();
        }

        return File(entry.File, ServiceRecordFile.ContentType, entry.FileName);
    }
}