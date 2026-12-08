using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Who signs CS Form No. 6. The form itself is prescribed by the Civil Service Commission, so only the
/// people and the office are editable here - never the box labels or the leave types.
/// </summary>
[Authorize(Policy = Policies.HrOrAdmin)]
[Route("HR/Leave/form")]
public sealed class LeaveTemplateController(IFormTemplateService templates, ILeaveService leave) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View("~/Views/Shared/_FormSignatoriesPage.cshtml", await ModelAsync(null, ct));

    [HttpPost("")]
    public async Task<IActionResult> Index([Bind(Prefix = "Form")] FormTemplateForm form, CancellationToken ct)
    {
        var result = await templates.SaveAsync(FormTemplateService.Leave, form, User.GetUserId(), ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        return View("~/Views/Shared/_FormSignatoriesPage.cshtml", await ModelAsync(form, ct));
    }

    private async Task<FormTemplateViewModel> ModelAsync(FormTemplateForm? posted, CancellationToken ct)
    {
        var template = await templates.GetAsync(FormTemplateService.Leave, ct);
        var editor = template.UpdatedById is int id ? (await leave.GetSubjectAsync(id, ct))?.FullName : null;

        return new FormTemplateViewModel
        {
            Form = posted ?? FormTemplateForm.From(template),
            FormName = "CS Form No. 6",
            Heading = "Leave form signatories",
            Intro = "The names printed on every leave form. The form's own wording is set by the Civil Service Commission and cannot be changed here.",
            Icon = "calendar-check",
            CertifierLabel = "Certifies the leave credits (7.A)",
            ShortApproverLabel = "Approves five working days or less",
            LongApproverLabel = "Approves beyond five working days",
            SaveUrl = Url.Action(nameof(Index))!,
            PreviewUrl = Url.Action("Sample", new { })!,
            BackUrl = Url.Action("Index", "Leave")!,
            BackLabel = "Back to leave records",
            UpdatedBy = editor,
            UpdatedAt = template.UpdatedAt,
        };
    }

    /// <summary>A filled sample, so HR can see where the names land before anyone files a real request.</summary>
    [HttpGet("sample")]
    public Task<IActionResult> Sample([FromServices] LeavePrinter printer, CancellationToken ct) =>
        printer.SampleAsync(this, User.GetUserId() ?? 0, Url.Action(nameof(Index))!, "Back to the signatories", ct);
}