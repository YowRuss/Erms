using Erms.Infrastructure;
using Erms.Models.ViewModels;
using Erms.Services.MasterData;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>Module 12: Holidays calendar (Regular Holiday, Special Non-Working, School Suspension).</summary>
[Authorize(Policy = Policies.HrOrAdmin)]
public sealed class HolidaysController(IHolidayService holidays, IAppClock clock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? year, string? type, CancellationToken ct) =>
        View(await BuildIndexAsync(NormalizeYear(year), type, new HolidayInputModel(), openModal: false, ct));

    [HttpPost]
    public async Task<IActionResult> Save([Bind(Prefix = "Form")] HolidayInputModel form, [FromQuery] int? year, [FromQuery] string? type, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await holidays.SaveAsync(form, ct);
            if (result.Succeeded)
            {
                TempData["Success"] = result.Message;
                return RedirectToAction(nameof(Index), new { year = form.HolidayDate!.Value.Year, type });
            }

            ModelState.AddServiceErrors(result, "Form.");
        }

        return View(nameof(Index), await BuildIndexAsync(NormalizeYear(year), type, form, openModal: true, ct));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id, [FromQuery] int? year, [FromQuery] string? type, CancellationToken ct)
    {
        var result = await holidays.DeleteAsync(id, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? result.Message : result.Errors[0].Message;
        return RedirectToAction(nameof(Index), new { year, type });
    }

    [HttpPost]
    public async Task<IActionResult> LoadRegular(int year, CancellationToken ct)
    {
        var result = await holidays.LoadRegularHolidaysAsync(year, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? result.Message : result.Errors[0].Message;
        return RedirectToAction(nameof(Index), new { year });
    }

    private int NormalizeYear(int? year) => year is >= 2000 and <= 2100 ? year.Value : clock.Today.Year;

    private async Task<HolidayIndexViewModel> BuildIndexAsync(int year, string? type, HolidayInputModel form, bool openModal, CancellationToken ct)
    {
        var list = await holidays.ListAsync(year, type, ct);
        return new HolidayIndexViewModel
        {
            Year = year,
            Type = type,
            Holidays = list,
            Months = holidays.BuildCalendar(year, list),
            Today = clock.Today,
            Form = form,
            OpenModal = openModal,
        };
    }
}
