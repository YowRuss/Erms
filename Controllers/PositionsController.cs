using Erms.Infrastructure;
using Erms.Models.ViewModels;
using Erms.Services.MasterData;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>Module 12: Positions CRUD.</summary>
[Authorize(Policy = Policies.HrOrAdmin)]
public sealed class PositionsController(IPositionService positions) : Controller
{
    private const int PageSize = 15;

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] PositionQuery query, CancellationToken ct) =>
        View(await BuildIndexAsync(query, new PositionInputModel(), openModal: false, ct));

    [HttpPost]
    public async Task<IActionResult> Create([Bind(Prefix = "Form")] PositionInputModel form, [FromQuery] PositionQuery query, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await positions.CreateAsync(form, ct);
            if (result.Succeeded)
            {
                TempData["Success"] = result.Message;
                return RedirectToAction(nameof(Index), new { query.Search, query.Category, query.Page });
            }

            ModelState.AddServiceErrors(result, "Form.");
        }

        return View(nameof(Index), await BuildIndexAsync(query, form, openModal: true, ct));
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, [Bind(Prefix = "Form")] PositionInputModel form, [FromQuery] PositionQuery query, CancellationToken ct)
    {
        form.Id = id;
        if (ModelState.IsValid)
        {
            var result = await positions.UpdateAsync(id, form, ct);
            if (result.Succeeded)
            {
                TempData["Success"] = result.Message;
                return RedirectToAction(nameof(Index), new { query.Search, query.Category, query.Page });
            }

            ModelState.AddServiceErrors(result, "Form.");
        }

        return View(nameof(Index), await BuildIndexAsync(query, form, openModal: true, ct));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id, [FromQuery] PositionQuery query, CancellationToken ct)
    {
        var result = await positions.DeleteAsync(id, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? result.Message : result.Errors[0].Message;
        return RedirectToAction(nameof(Index), new { query.Search, query.Category, query.Page });
    }

    private async Task<PositionIndexViewModel> BuildIndexAsync(PositionQuery query, PositionInputModel form, bool openModal, CancellationToken ct) => new()
    {
        Query = query,
        Results = await positions.SearchAsync(query, PageSize, ct),
        Form = form,
        OpenModal = openModal,
    };
}
