using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Cto;
using Erms.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Who signs HRDS-PAD Form No. 08. The form itself is prescribed by the HRDS, so only the people and
/// the office are editable here - never the box labels or the rules printed on it.
/// </summary>
[Authorize(Policy = Policies.HrOrAdmin)]
[Route("HR/Cto/form")]
public sealed class CtoTemplateController(IFormTemplateService templates, ILeaveService leave) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View("~/Views/Shared/_FormSignatoriesPage.cshtml", await ModelAsync(null, ct));

    [HttpPost("")]
    public async Task<IActionResult> Index([Bind(Prefix = "Form")] FormTemplateForm form, CancellationToken ct)
    {
        var result = await templates.SaveAsync(FormTemplateService.Cto, form, User.GetUserId(), ct);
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
        var template = await templates.GetAsync(FormTemplateService.Cto, ct);
        var editor = template.UpdatedById is int id ? (await leave.GetSubjectAsync(id, ct))?.FullName : null;

        return new FormTemplateViewModel
        {
            Form = posted ?? FormTemplateForm.From(template),
            FormName = "HRDS-PAD Form No. 08",
            Heading = "CTO form signatories",
            Intro = "The names printed on every CTO form. The form's own wording and its four rules are set by the HRDS and cannot be changed here.",
            Icon = "clock",
            CertifierLabel = "Certifies the compensatory overtime credits",
            ShortApproverLabel = "Approves five days or less",
            LongApproverLabel = "Approves beyond five days",
            SaveUrl = Url.Action(nameof(Index))!,
            PreviewUrl = Url.Action("Sample", new { })!,
            BackUrl = Url.Action("Index", "Cto")!,
            BackLabel = "Back to CTO records",
            UpdatedBy = editor,
            UpdatedAt = template.UpdatedAt,
        };
    }

    /// <summary>A filled sample, so HR can see where the names land before anyone files a real request.</summary>
    [HttpGet("sample")]
    public Task<IActionResult> Sample([FromServices] CtoPrinter printer, CancellationToken ct) =>
        printer.SampleAsync(this, User.GetUserId() ?? 0, Url.Action(nameof(Index))!, "Back to the signatories", ct);
}