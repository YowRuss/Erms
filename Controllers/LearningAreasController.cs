using Erms.Infrastructure;
using Erms.Models.ViewModels;
using Erms.Services.MasterData;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>Module 12: Learning Areas CRUD.</summary>
[Authorize(Policy = Policies.HrOrAdmin)]
public sealed class LearningAreasController(ILearningAreaService learningAreas) : Controller
{
    private const int PageSize = 15;

    [HttpGet]
    public async Task<IActionResult> Index(string? search, int page = 1, CancellationToken ct = default) =>
        View(await BuildIndexAsync(search, page, new LearningAreaInputModel(), openModal: false, ct));

    [HttpPost]
    public async Task<IActionResult> Save([Bind(Prefix = "Form")] LearningAreaInputModel form, [FromQuery] string? search, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        if (ModelState.IsValid)
        {
            var result = await learningAreas.SaveAsync(form, ct);
            if (result.Succeeded)
            {
                TempData["Success"] = result.Message;
                return RedirectToAction(nameof(Index), new { search, page });
            }

            ModelState.AddServiceErrors(result, "Form.");
        }

        return View(nameof(Index), await BuildIndexAsync(search, page, form, openModal: true, ct));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id, [FromQuery] string? search, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var result = await learningAreas.DeleteAsync(id, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? result.Message : result.Errors[0].Message;
        return RedirectToAction(nameof(Index), new { search, page });
    }

    private async Task<LearningAreaIndexViewModel> BuildIndexAsync(
        string? search, int page, LearningAreaInputModel form, bool openModal, CancellationToken ct) => new()
    {
        Search = search,
        Results = await learningAreas.SearchAsync(search, page, PageSize, ct),
        Form = form,
        OpenModal = openModal,
    };
}
