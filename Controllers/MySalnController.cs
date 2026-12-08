using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Saln;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Module 4: the signed-in employee's own SALN (2025 SALN Form). Every action is limited to the cookie's
/// user id, so another employee's SALN id simply returns 404. HR views SALNs read-only under /HR/Employees.
/// </summary>
[Authorize(Policy = Policies.Employee)]
[Route("My/Saln")]
public sealed class MySalnController(ISalnService salns, IAppClock clock) : Controller
{
    private int UserId => User.GetUserId() ?? throw new InvalidOperationException("Signed-in user has no id.");

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await ListAsync(null, ct));

    /// <summary>Starts a SALN for a compliance type and date, pre-filled from the last SALN or the PDS.</summary>
    [HttpPost("start")]
    public async Task<IActionResult> Create(SalnForm start, bool copyPrevious, CancellationToken ct)
    {
        var result = await salns.CreateAsync(UserId, start, copyPrevious, ct);
        if (!result.Succeeded)
        {
            ModelState.Clear();
            ModelState.AddServiceErrors(result);
            return View(nameof(Index), await ListAsync(start, ct));
        }

        TempData["Success"] = result.Message;
        return RedirectToAction(nameof(Edit), new { salnId = result.Value });
    }

    [HttpGet("{salnId:int}")]
    public async Task<IActionResult> Edit(int salnId, CancellationToken ct)
    {
        var saln = await salns.GetAsync(salnId, UserId, ct);
        return saln is null ? NotFound() : View(await EditModelAsync(saln, null, ct));
    }

    /// <summary>Save (go=stay) or save and submit to HR (go=submit).</summary>
    [HttpPost("{salnId:int}")]
    public async Task<IActionResult> Save(int salnId, SalnForm form, string? go, CancellationToken ct)
    {
        var result = await salns.SaveAsync(UserId, salnId, form, ct);
        if (!result.Succeeded)
        {
            var saln = await salns.GetAsync(salnId, UserId, ct);
            if (saln is null)
            {
                return NotFound();
            }

            if (saln.Status != SalnStatuses.Draft)
            {
                TempData["Error"] = result.Errors[0].Message;
                return RedirectToAction(nameof(Edit), new { salnId });
            }

            ModelState.Clear();
            ModelState.AddServiceErrors(result);
            return View(nameof(Edit), await EditModelAsync(saln, form, ct));
        }

        if (go == "submit")
        {
            var submitted = await salns.SubmitAsync(UserId, salnId, ct);
            if (submitted.Succeeded)
            {
                TempData["Success"] = submitted.Message;
            }
            else
            {
                TempData["Error"] = "Saved, but not submitted yet. " + submitted.Errors[0].Message;
            }
        }
        else
        {
            TempData["Success"] = result.Message;
        }

        return RedirectToAction(nameof(Edit), new { salnId });
    }

    [HttpPost("{salnId:int}/delete")]
    public async Task<IActionResult> Delete(int salnId, CancellationToken ct)
    {
        var result = await salns.DeleteAsync(UserId, salnId, ct);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Errors[0].Message;
            return RedirectToAction(nameof(Edit), new { salnId });
        }

        TempData["Success"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>The filled SALN drawn like the printed form, before downloading the Word file.</summary>
    [HttpGet("{salnId:int}/preview")]
    public async Task<IActionResult> Preview(int salnId, CancellationToken ct)
    {
        var saln = await salns.GetAsync(salnId, UserId, ct);
        var declarant = saln is null ? null : await salns.GetDeclarantAsync(UserId, ct);
        if (saln is null || declarant is null)
        {
            return NotFound();
        }

        return View("~/Views/Shared/Saln/Preview.cshtml", new SalnPreviewViewModel
        {
            Saln = saln,
            Declarant = declarant,
            FileName = SalnWordExporter.FileName(saln, declarant),
            DownloadUrl = Url.Action(nameof(Export), new { salnId })!,
            BackUrl = Url.Action(nameof(Edit), new { salnId })!,
            BackLabel = "Back to my SALN",
        });
    }

    /// <summary>The SALN written into the 2025 SALN Form (Word).</summary>
    [HttpGet("{salnId:int}/export")]
    public async Task<IActionResult> Export(int salnId, [FromServices] ISalnWordExporter exporter, CancellationToken ct)
    {
        if (await salns.GetAsync(salnId, UserId, ct) is null)
        {
            return NotFound();
        }

        var result = await exporter.ExportAsync(salnId, UserId, ct);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Errors[0].Message;
            return RedirectToAction(nameof(Edit), new { salnId });
        }

        return File(result.Value!.Content, SalnExportFile.ContentType, result.Value.FileName);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<SalnListViewModel> ListAsync(SalnForm? start, CancellationToken ct)
    {
        var today = clock.Today;
        return new SalnListViewModel
        {
            Filings = await salns.ListAsync(UserId, ct),
            SuggestedYear = today.Year - 1,
            CurrentYear = today.Year,
            Start = start,
        };
    }

    private async Task<SalnEditViewModel> EditModelAsync(SalnInfo saln, SalnForm? posted, CancellationToken ct)
    {
        var declarant = await salns.GetDeclarantAsync(UserId, ct)
            ?? new SalnDeclarant(User.Identity?.Name ?? "", "", null, null);
        var draft = saln.Status == SalnStatuses.Draft;
        return new SalnEditViewModel
        {
            SalnId = saln.Id,
            Form = posted ?? salns.ToForm(saln),
            Declarant = declarant,
            Status = saln.Status,
            ReadOnly = !draft,
            SubmittedAt = saln.SubmittedAt,
            UpdatedAt = saln.UpdatedAt,
            Missing = draft ? salns.Missing(saln) : [],
            PreviewUrl = Url.Action(nameof(Preview), new { salnId = saln.Id })!,
            BackUrl = Url.Action(nameof(Index))!,
            BackLabel = "My SALN",
            SaveUrl = draft ? Url.Action(nameof(Save), new { salnId = saln.Id }) : null,
            DeleteUrl = draft ? Url.Action(nameof(Delete), new { salnId = saln.Id }) : null,
            HasPostedValues = posted is not null,
        };
    }
}