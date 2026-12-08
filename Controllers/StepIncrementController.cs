using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Salary;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Step increments: who is due, and the per-employee history behind it.
///
/// Nothing is granted automatically. CSC-DBM JC No. 1 s. 2012 requires three years of continuous
/// *satisfactory* service, and only HR can confirm the rating, so the list proposes and a person decides.
/// </summary>
[Authorize(Policy = Policies.HrOrAdmin)]
[Route("HR/StepIncrements")]
public sealed class StepIncrementController(
    ISalaryService salary, ISalaryMatrixService matrices, StepIncrementScanner scanner, IAppClock clock) : Controller
{
    private int EditorId => User.GetUserId() ?? 0;

    [HttpGet("")]
    public async Task<IActionResult> Index(DateOnly? asOf, CancellationToken ct)
    {
        var date = asOf ?? clock.Today;
        var setting = await salary.GetSettingAsync(ct);
        return View(new StepIncrementListViewModel
        {
            Candidates = await salary.ListEligibleAsync(date, ct),
            AsOf = date,
            IntervalMonths = setting.StepIntervalMonths,
            LastScanAt = setting.LastScanAt,
            HasMatrix = (await matrices.ListAsync(ct)).Any(m => m.CellCount > 0),
        });
    }

    /// <summary>Runs the nightly scan now, so HR need not wait for it to notice.</summary>
    [HttpPost("scan")]
    public async Task<IActionResult> Scan(CancellationToken ct)
    {
        var count = await scanner.ScanAsync(ct);
        TempData["Success"] = count == 0
            ? "Checked. Nobody is due a step increment today."
            : $"Checked. {count} employee{(count == 1 ? " is" : "s are")} due a step increment.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Grants the next step to one employee from the worklist.</summary>
    [HttpPost("grant")]
    public async Task<IActionResult> Grant(int userId, int step, DateOnly effectiveFrom, CancellationToken ct)
    {
        var result = await salary.GrantStepAsync(new StepGrantForm
        {
            UserId = userId,
            Step = step.ToString(System.Globalization.CultureInfo.InvariantCulture),
            EffectiveFrom = effectiveFrom.ToString("yyyy-MM-dd"),
            Reason = StepReasons.LengthOfService,
        }, EditorId, ct);

        TempData[result.Succeeded ? "Success" : "Error"] = result.Message ?? result.Errors.FirstOrDefault()?.Message;
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ one employee

    [HttpGet("employee/{userId:int}")]
    public async Task<IActionResult> History(int userId, CancellationToken ct)
    {
        var model = await HistoryModelAsync(userId, null, ct);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost("employee/{userId:int}")]
    public async Task<IActionResult> History(int userId, [Bind(Prefix = "Form")] StepGrantForm form, CancellationToken ct)
    {
        form.UserId = userId;
        var result = await salary.GrantStepAsync(form, EditorId, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(History), new { userId });
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        var model = await HistoryModelAsync(userId, form, ct);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost("employee/{userId:int}/delete/{id:int}")]
    public async Task<IActionResult> DeleteStep(int userId, int id, CancellationToken ct)
    {
        var result = await salary.DeleteStepAsync(id, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message ?? result.Errors.FirstOrDefault()?.Message;
        return RedirectToAction(nameof(History), new { userId });
    }

    private async Task<StepHistoryViewModel?> HistoryModelAsync(int userId, StepGrantForm? posted, CancellationToken ct)
    {
        var history = await salary.GetHistoryAsync(userId, ct);
        if (history is null)
        {
            return null;
        }

        return new StepHistoryViewModel
        {
            History = history,
            Form = posted ?? new StepGrantForm
            {
                UserId = userId,
                // The obvious next entry: one step up, on the date it falls due.
                Step = history.Rows.Count == 0 ? "1" : Math.Min(8, history.Rows[0].Step + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                EffectiveFrom = (history.NextDueOn ?? clock.Today).ToString("yyyy-MM-dd"),
                Reason = history.Rows.Count == 0 ? StepReasons.Initial : StepReasons.LengthOfService,
            },
            HasMatrix = (await matrices.ListAsync(ct)).Any(m => m.CellCount > 0),
        };
    }
}