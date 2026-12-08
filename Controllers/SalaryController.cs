using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Salary;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// The salary schedules and the step increment rule. Admin-only: these figures drive what prints on
/// every leave form, so changing them is a master-data act, not day-to-day HR work.
/// </summary>
[Authorize(Policy = Policies.AdminOnly)]
[Route("HR/Salary")]
public sealed class SalaryController(ISalaryMatrixService matrices, ISalaryService salary) : Controller
{
    private int EditorId => User.GetUserId() ?? 0;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await ListModelAsync(null, ct));

    [HttpPost("")]
    public async Task<IActionResult> Create([Bind(Prefix = "Form")] SalaryMatrixForm form, CancellationToken ct)
    {
        var result = await matrices.SaveAsync(form, EditorId, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Edit), new { id = result.Value });
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        return View(nameof(Index), await ListModelAsync(form, ct));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var model = await EditModelAsync(id, null, null, ct);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost("{id:int}")]
    public async Task<IActionResult> Edit(int id, [Bind(Prefix = "Form")] SalaryMatrixForm form, CancellationToken ct)
    {
        form.Id = id;
        var result = await matrices.SaveAsync(form, EditorId, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Edit), new { id });
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        var model = await EditModelAsync(id, form, null, ct);
        return model is null ? NotFound() : View(model);
    }

    /// <summary>Replaces every amount in the schedule from a pasted table. All or nothing.</summary>
    [HttpPost("{id:int}/import")]
    public async Task<IActionResult> Import(int id, string? pasted, CancellationToken ct)
    {
        var result = await matrices.ImportCellsAsync(id, pasted, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Edit), new { id });
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        var model = await EditModelAsync(id, null, pasted, ct);
        return model is null ? NotFound() : View(nameof(Edit), model);
    }

    /// <summary>Saves the grid as edited. The posted grid is the whole schedule.</summary>
    [HttpPost("{id:int}/cells")]
    public async Task<IActionResult> Cells(int id, [FromForm] Dictionary<string, string?> cells, CancellationToken ct)
    {
        var result = await matrices.SaveCellsAsync(id, cells, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Edit), new { id });
        }

        foreach (var error in result.Errors)
        {
            // Record what was typed as well as why it failed, so the box can show it back.
            if (cells.TryGetValue(FormKey(error.Field), out var typed))
            {
                ModelState.SetModelValue(error.Field, typed, typed);
            }

            ModelState.AddModelError(error.Field, error.Message);
        }

        var model = await EditModelAsync(id, null, null, ct);
        return model is null ? NotFound() : View(nameof(Edit), model);
    }

    /// <summary>"Cells[11-1]" is how the error is keyed; "cells[11-1]" is how the form posts it.</summary>
    private static string FormKey(string field) =>
        field.StartsWith("Cells[", StringComparison.Ordinal) ? string.Concat("cells", field.AsSpan(5)) : field;

    /// <summary>Starts a schedule from an existing one, so a new tranche is not keyed in from scratch.</summary>
    [HttpPost("{id:int}/copy")]
    public async Task<IActionResult> Copy(int id, int sourceId, string? percent, CancellationToken ct)
    {
        var result = await matrices.CopyFromAsync(id, sourceId, percent, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Edit), new { id });
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        var model = await EditModelAsync(id, null, null, ct);
        return model is null ? NotFound() : View(nameof(Edit), model);
    }

    [HttpPost("{id:int}/delete")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var result = await matrices.DeleteAsync(id, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message ?? result.Errors.FirstOrDefault()?.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("setting")]
    public async Task<IActionResult> Setting(int stepIntervalMonths, int maxStep, CancellationToken ct)
    {
        var result = await salary.SaveSettingAsync(stepIntervalMonths, maxStep, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message ?? result.Errors.FirstOrDefault()?.Message;
        return RedirectToAction(nameof(Index));
    }

    private async Task<SalaryMatrixListViewModel> ListModelAsync(SalaryMatrixForm? posted, CancellationToken ct)
    {
        var setting = await salary.GetSettingAsync(ct);
        return new SalaryMatrixListViewModel
        {
            Matrices = await matrices.ListAsync(ct),
            Form = posted ?? new SalaryMatrixForm(),
            IntervalMonths = setting.StepIntervalMonths,
            MaxStep = setting.MaxStep,
            LastScanAt = setting.LastScanAt,
            LastScanEligible = setting.LastScanEligible,
        };
    }

    private async Task<SalaryMatrixEditViewModel?> EditModelAsync(
        int id, SalaryMatrixForm? posted, string? pasted, CancellationToken ct)
    {
        var detail = await matrices.GetAsync(id, ct);
        if (detail is null)
        {
            return null;
        }

        return new SalaryMatrixEditViewModel
        {
            Detail = detail,
            Others = [.. (await matrices.ListAsync(ct)).Where(m => m.Id != id && m.CellCount > 0)],
            Form = posted ?? new SalaryMatrixForm
            {
                Id = detail.Id,
                Name = detail.Name,
                EffectiveFrom = detail.EffectiveFrom.ToString("yyyy-MM-dd"),
                Source = detail.Source,
            },
            Pasted = pasted,
            Steps = await matrices.StepsAsync(ct),
        };
    }
}