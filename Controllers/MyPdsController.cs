using Erms.Infrastructure;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Pds;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Module 3: the signed-in employee's own Personal Data Sheet (CS Form 212). Every action works on the
/// cookie's user id only, so there is no id to tamper with; HR/Admin view PDSs read-only under /HR/Employees.
/// </summary>
[Authorize(Policy = Policies.Employee)]
[Route("My/Pds")]
public sealed class MyPdsController(IPdsService pds) : Controller
{
    private const long MaxPage4Request = 8 * 1024 * 1024;

    private int UserId => User.GetUserId() ?? throw new InvalidOperationException("Signed-in user has no id.");

    [HttpGet("")]
    public async Task<IActionResult> Index(string? tab, CancellationToken ct)
    {
        var model = await BuildAsync(tab, ct);
        return model is null ? NotFound() : View(model);
    }

    /// <summary>The PDS filled into the official CS Form No. 212 (Revised 2026) workbook.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromServices] IPdsExcelExporter exporter, CancellationToken ct)
    {
        var result = await exporter.ExportAsync(UserId, ct);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        return File(result.Value!.Content, PdsExportFile.ContentType, result.Value.FileName);
    }
    /// <summary>The filled CS Form 212 drawn page by page (like a PDF) before downloading it.</summary>
    [HttpGet("preview")]
    public async Task<IActionResult> Preview([FromServices] IPdsPreviewService previews, CancellationToken ct)
    {
        var result = await previews.CreateAsync(UserId, UserId, (token, key) => Url.Action("Media", "PdsPreview", new { token, key })!, ct);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Errors[0].Message;
            return RedirectToAction(nameof(Index));
        }

        var preview = result.Value!;
        return View("~/Views/Shared/Pds/Preview.cshtml", new PdsPreviewViewModel
        {
            EmployeeName = User.FindFirst(ErmsClaims.FullName)?.Value ?? User.Identity?.Name ?? "",
            FileName = preview.FileName,
            DownloadUrl = Url.Action("Download", "PdsPreview", new { token = preview.Token, fallback = Url.Action(nameof(Export)) })!,
            BackUrl = Url.Action(nameof(Index))!,
            BackLabel = "Back to my PDS",
            Preview = preview.Rendered,
        });
    }

    [HttpPost("personal")]
    public async Task<IActionResult> SavePersonal(
        [FromForm(Name = "Personal")] Dictionary<string, string?>? personal,
        bool sameAsResidential,
        string? go,
        CancellationToken ct)
    {
        personal ??= [];
        var result = await pds.SavePersonalAsync(UserId, personal, sameAsResidential, ct);
        return await AfterSaveAsync(result, "personal", go, m =>
        {
            m.PostedGroups["Personal"] = personal;
            m.PostedSameAsResidential = sameAsResidential;
        }, ct);
    }

    [HttpPost("family")]
    public async Task<IActionResult> SaveFamily(
        [FromForm(Name = "Spouse")] Dictionary<string, string?>? spouse,
        [FromForm(Name = "Father")] Dictionary<string, string?>? father,
        [FromForm(Name = "Mother")] Dictionary<string, string?>? mother,
        [FromForm(Name = "Children")] List<Dictionary<string, string?>>? children,
        string? go,
        CancellationToken ct)
    {
        spouse ??= [];
        father ??= [];
        mother ??= [];
        var rows = Rows(children);
        var result = await pds.SaveFamilyAsync(UserId, spouse, father, mother, rows, ct);
        return await AfterSaveAsync(result, "family", go, m =>
        {
            m.PostedGroups["Spouse"] = spouse;
            m.PostedGroups["Father"] = father;
            m.PostedGroups["Mother"] = mother;
            m.PostedLists["children"] = rows;
        }, ct);
    }

    /// <summary>education, eligibility, work, voluntary, training, other, references.</summary>
    [HttpPost("list/{section}")]
    public async Task<IActionResult> SaveList(
        string section,
        [FromForm(Name = "Rows")] List<Dictionary<string, string?>>? posted,
        string? go,
        CancellationToken ct)
    {
        if (PdsSchema.List(section) is null)
        {
            return NotFound();
        }

        var rows = Rows(posted);
        var result = await pds.SaveListAsync(UserId, section, rows, ct);
        return await AfterSaveAsync(result, section, go, m => m.PostedLists[section] = rows, ct);
    }

    [HttpPost("questions")]
    public async Task<IActionResult> SaveQuestions(
        [FromForm(Name = "Questions")] Dictionary<string, string?>? answers,
        string? go,
        CancellationToken ct)
    {
        answers ??= [];
        var result = await pds.SaveQuestionsAsync(UserId, answers, ct);
        return await AfterSaveAsync(result, "questions", go, m => m.PostedGroups["Questions"] = answers, ct);
    }

    [HttpPost("page4")]
    [RequestSizeLimit(MaxPage4Request)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxPage4Request)]
    public async Task<IActionResult> SavePage4(
        [FromForm(Name = "Page4")] Dictionary<string, string?>? page4,
        IFormFile? passportPhoto,
        IFormFile? rightThumbmark,
        IFormFile? eSignature,
        string? go,
        CancellationToken ct)
    {
        page4 ??= [];
        var images = new Dictionary<string, IFormFile?>
        {
            ["photo"] = passportPhoto,
            ["thumbmark"] = rightThumbmark,
            ["signature"] = eSignature,
        };

        var result = await pds.SavePage4Async(UserId, page4, images, ct);
        return await AfterSaveAsync(result, "page4", go, m => m.PostedGroups["Page4"] = page4, ct);
    }

    /// <summary>The employee's own passport photo, thumbmark or signature.</summary>
    [HttpGet("image/{kind}")]
    public async Task<IActionResult> Image(string kind, CancellationToken ct)
    {
        var image = await pds.GetImageAsync(UserId, kind, ct);
        return image is { } i ? File(i.Bytes, i.ContentType) : NotFound();
    }

    // ------------------------------------------------------------------ helpers

    private async Task<PdsWorkspaceViewModel?> BuildAsync(string? tab, CancellationToken ct)
    {
        var model = await pds.BuildWorkspaceAsync(UserId, tab, readOnly: false,
            t => Url.Action(nameof(Index), new { tab = t })!,
            kind => Url.Action(nameof(Image), new { kind })!,
            ct);
        if (model is not null)
        {
            model.ExportUrl = Url.Action(nameof(Export));
            model.PreviewUrl = Url.Action(nameof(Preview));
        }

        return model;
    }

    private static IReadOnlyList<IReadOnlyDictionary<string, string?>> Rows(List<Dictionary<string, string?>>? posted) =>
        (posted ?? []).Select(r => (IReadOnlyDictionary<string, string?>)(r ?? [])).ToList();

    /// <summary>Success: message + redirect (Save stays, "Save &amp; next" moves on). Failure: same tab with the posted values and errors.</summary>
    private async Task<IActionResult> AfterSaveAsync(ServiceResult result, string tab, string? go, Action<PdsWorkspaceViewModel> keepPosted, CancellationToken ct)
    {
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            var next = go == "next" ? PdsSchema.Next(PdsSchema.Tab(tab))?.Key ?? tab : tab;
            return RedirectToAction(nameof(Index), new { tab = next });
        }

        ModelState.Clear();
        ModelState.AddServiceErrors(result);

        var model = await BuildAsync(tab, ct);
        if (model is null)
        {
            return NotFound();
        }

        keepPosted(model);
        return View(nameof(Index), model);
    }
}