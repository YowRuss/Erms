using Erms.Infrastructure;
using Erms.Models.ViewModels;
using Erms.Services.Staff;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Module 5: the signed-in employee's own Service Record, read-only. HR keeps it; the employee can read it,
/// preview the printed form and download it for an application or a loan.
/// </summary>
[Authorize(Policy = Policies.Employee)]
[Route("My/ServiceRecord")]
public sealed class MyServiceRecordController(IServiceRecordService records) : Controller
{
    private int UserId => User.GetUserId() ?? throw new InvalidOperationException("Signed-in user has no id.");

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var form = await records.GetFormAsync(UserId, ct);
        var subject = form is null ? null : await records.GetSubjectAsync(UserId, ct);
        if (form is null || subject is null)
        {
            return NotFound();
        }

        return View(new ServiceRecordEditViewModel
        {
            Form = form,
            Subject = subject,
            ReadOnly = true,
            UpdatedAt = await records.LastUpdatedAsync(UserId, ct),
            Missing = records.Missing(subject, await records.GetTemplateAsync(ct), form.Rows.Count),
            PreviewUrl = Url.Action(nameof(Preview))!,
            BackUrl = Url.Action("Employee", "Dashboard")!,
            BackLabel = "Dashboard",
        });
    }

    /// <summary>The filled Service Record drawn like the printed form, before downloading the workbook.</summary>
    [HttpGet("preview")]
    public async Task<IActionResult> Preview([FromServices] IServiceRecordPreviewService previews, CancellationToken ct)
    {
        var subject = await records.GetSubjectAsync(UserId, ct);
        if (subject is null)
        {
            return NotFound();
        }

        var back = Url.Action(nameof(Index))!;
        var preview = await previews.CreateAsync(UserId, UserId, (token, key) =>
            Url.Action("Media", "ServiceRecordPreview", new { token, key })!, ct);
        if (!preview.Succeeded || preview.Value is null)
        {
            TempData["Error"] = preview.Errors[0].Message;
            return LocalRedirect(back);
        }

        return View("~/Views/Shared/ServiceRecord/Preview.cshtml", new ServiceRecordPreviewViewModel
        {
            Heading = $"Service Record · {subject.FullName}",
            Subtitle = "DepEd Service Record",
            FileName = preview.Value.FileName,
            DownloadUrl = Url.Action("Download", "ServiceRecordPreview",
                new { token = preview.Value.Token, fallback = Url.Action(nameof(Export)) })!,
            BackUrl = back,
            BackLabel = "Back to my Service Record",
            Preview = preview.Value.Rendered,
        });
    }

    /// <summary>The Service Record workbook, straight from a fresh export.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromServices] IServiceRecordExporter exporter, CancellationToken ct)
    {
        var result = await exporter.ExportAsync(UserId, ct);
        if (!result.Succeeded || result.Value is null)
        {
            TempData["Error"] = result.Errors[0].Message;
            return RedirectToAction(nameof(Index));
        }

        return File(result.Value.Content, ServiceRecordFile.ContentType, result.Value.FileName);
    }
}