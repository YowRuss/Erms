using Erms.Infrastructure;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Staff;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// The wording printed on every Service Record: the letterhead, the two certifications and the signatory.
/// Editing it here means a new region, division, school or principal needs no new template file.
/// </summary>
[Authorize(Policy = Policies.HrOrAdmin)]
[Route("HR/ServiceRecordTemplate")]
public sealed class ServiceRecordTemplateController(IServiceRecordService records) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await ModelAsync(null, ct));

    [HttpPost("")]
    public async Task<IActionResult> Save(ServiceRecordTemplateForm form, CancellationToken ct)
    {
        var result = await records.SaveTemplateAsync(form, User.GetUserId(), ct);
        if (!result.Succeeded)
        {
            ModelState.Clear();
            ModelState.AddServiceErrors(result);
            return View(nameof(Index), await ModelAsync(form, ct));
        }

        TempData["Success"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>A two-line sample Service Record, so the wording can be checked without opening an employee.</summary>
    [HttpGet("preview")]
    public async Task<IActionResult> Preview([FromServices] IServiceRecordPreviewService previews, CancellationToken ct)
    {
        var back = Url.Action(nameof(Index))!;
        var preview = await previews.CreateSampleAsync(User.GetUserId() ?? 0, (token, key) =>
            Url.Action("Media", "ServiceRecordPreview", new { token, key })!, ct);
        if (!preview.Succeeded || preview.Value is null)
        {
            TempData["Error"] = preview.Errors[0].Message;
            return LocalRedirect(back);
        }

        return View("~/Views/Shared/ServiceRecord/Preview.cshtml", new ServiceRecordPreviewViewModel
        {
            Heading = "Service Record template · sample",
            Subtitle = "Sample employee, two service lines",
            FileName = preview.Value.FileName,
            DownloadUrl = Url.Action("Download", "ServiceRecordPreview", new { token = preview.Value.Token })!,
            BackUrl = back,
            BackLabel = "Back to the template",
            Preview = preview.Value.Rendered,
        });
    }

    private async Task<ServiceRecordTemplateViewModel> ModelAsync(ServiceRecordTemplateForm? posted, CancellationToken ct)
    {
        var template = await records.GetTemplateAsync(ct);
        return new ServiceRecordTemplateViewModel
        {
            Form = posted ?? ToForm(template),
            UpdatedAt = template.UpdatedAt == default ? null : template.UpdatedAt,
            PreviewUrl = Url.Action(nameof(Preview))!,
        };
    }

    private static ServiceRecordTemplateForm ToForm(ServiceRecordTemplate t) => new()
    {
        Line1 = t.Line1,
        Line2 = t.Line2,
        Line3 = t.Line3,
        Line4 = t.Line4,
        Line5 = t.Line5,
        Title = t.Title,
        NameNote = t.NameNote,
        CertificationText = t.CertificationText,
        IssuedText = t.IssuedText,
        NothingFollows = t.NothingFollows,
        CertifiedCorrect = t.CertifiedCorrect,
        SealNote = t.SealNote,
        SignatoryName = t.SignatoryName,
        SignatoryPosition = t.SignatoryPosition,
        PreparedBy = t.PreparedBy,
        UseDitto = t.UseDitto,
    };
}