using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Cto;
using Erms.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Module 7: the signed-in employee's own compensatory time-off. They file HRDS-PAD Form No. 08,
/// watch their COC balance, and print the filled form. Every action is scoped to their own user id.
/// </summary>
[Authorize(Policy = Policies.Employee)]
[Route("My/Cto")]
public sealed class MyCtoController(ICtoService cto, ILeaveService leave) : Controller
{
    private int UserId => User.GetUserId() ?? throw new InvalidOperationException("Signed-in user has no id.");

    // ------------------------------------------------------------------ my requests

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] CtoQuery query, CancellationToken ct)
    {
        return View(new CtoIndexViewModel
        {
            Results = await cto.ListAsync(query, UserId, ct),
            Query = query,
            Heading = "My CTO requests",
            Intro = "Every CTO application you have filed, newest first. Open one to see the filled form.",
            ShowEmployee = false,
            CanReview = false,
            ApplyUrl = Url.Action(nameof(Apply))!,
            Balance = await cto.GetBalanceAsync(UserId, ct),
            PageUrl = page => Url.Action(nameof(Index), new { query.Search, query.Status, page })!,
            PreviewUrl = id => Url.Action(nameof(Preview), new { id })!,
        });
    }

    /// <summary>The employee's own COC ledger, read-only: only HR can add credits.</summary>
    [HttpGet("credits")]
    public async Task<IActionResult> Credits(CancellationToken ct)
    {
        var subject = await leave.GetSubjectAsync(UserId, ct);
        if (subject is null)
        {
            return NotFound();
        }

        return View("~/Views/Cto/Credits.cshtml", new CtoCreditsViewModel
        {
            UserId = UserId,
            Subject = subject,
            Balance = await cto.GetBalanceAsync(UserId, ct),
            Ledger = await cto.LedgerAsync(UserId, ct),
            Form = new CtoCreditForm(),
            AddUrl = null,
            BackUrl = Url.Action(nameof(Index))!,
            BackLabel = "Back to my CTO requests",
        });
    }

    // ------------------------------------------------------------------ applying

    [HttpGet("apply")]
    public async Task<IActionResult> Apply(CancellationToken ct) => await ApplyView(new CtoForm(), false, ct);

    [HttpPost("apply")]
    public async Task<IActionResult> Apply([Bind(Prefix = "Form")] CtoForm form, CancellationToken ct)
    {
        var result = await cto.ApplyAsync(UserId, form, ct);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(error.Field, error.Message);
            }

            return await ApplyView(form, true, ct);
        }

        TempData["Success"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ApplyView(CtoForm form, bool posted, CancellationToken ct)
    {
        var subject = await leave.GetSubjectAsync(UserId, ct);
        if (subject is null)
        {
            return NotFound();
        }

        return View("Apply", new CtoApplyViewModel
        {
            Form = form,
            Subject = subject,
            Balance = await cto.GetBalanceAsync(UserId, ct),
            Today = DateOnly.FromDateTime(DateTime.Today),
            Missing = await leave.MissingAsync(UserId, ct),
            SaveUrl = Url.Action(nameof(Apply))!,
            BackUrl = Url.Action(nameof(Index))!,
            BackLabel = "Back to my CTO requests",
            HasPostedValues = posted,
        });
    }

    // ------------------------------------------------------------------ printing

    /// <summary>The sidebar's Print link: straight to the most recent form, or to Apply when there is none.</summary>
    [HttpGet("print")]
    public async Task<IActionResult> Print(CancellationToken ct)
    {
        if (await cto.LatestIdAsync(UserId, ct) is not int id)
        {
            TempData["Error"] = "You have no CTO application to print yet.";
            return RedirectToAction(nameof(Apply));
        }

        return RedirectToAction(nameof(Preview), new { id });
    }

    [HttpGet("{id:int}/preview")]
    public Task<IActionResult> Preview(int id, [FromServices] CtoPrinter printer, CancellationToken ct) =>
        printer.PreviewAsync(this, id, UserId, false, Url.Action(nameof(Index))!, "Back to my CTO requests", ct);

    [HttpGet("{id:int}/export")]
    public Task<IActionResult> Export(int id, [FromServices] CtoPrinter printer, CancellationToken ct) =>
        printer.ExportAsync(this, id, UserId, false, ct);
}