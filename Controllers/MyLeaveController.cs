using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Module 6: the signed-in employee's own leave. They file CS Form No. 6, watch it being reviewed,
/// and print the filled form. Every action is scoped to their own user id - no employee id is ever
/// taken from the request.
/// </summary>
[Authorize(Policy = Policies.Employee)]
[Route("My/Leave")]
public sealed class MyLeaveController(ILeaveService leave) : Controller
{
    private int UserId => User.GetUserId() ?? throw new InvalidOperationException("Signed-in user has no id.");

    // ------------------------------------------------------------------ my requests

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] LeaveQuery query, CancellationToken ct)
    {
        var results = await leave.ListAsync(query, UserId, ct);
        return View(new LeaveIndexViewModel
        {
            Results = results,
            Query = query,
            Heading = "My leave requests",
            Intro = "Every application you have filed, newest first. Open one to see the filled CS Form No. 6.",
            ShowEmployee = false,
            CanReview = false,
            ApplyUrl = Url.Action(nameof(Apply))!,
            Balance = await leave.GetBalanceAsync(UserId, ct),
            PageUrl = page => Url.Action(nameof(Index), new { query.Search, query.Status, query.LeaveType, page })!,
            PreviewUrl = id => Url.Action(nameof(Preview), new { id })!,
        });
    }

    // ------------------------------------------------------------------ applying

    [HttpGet("apply")]
    public async Task<IActionResult> Apply(CancellationToken ct) => await ApplyView(new LeaveForm(), false, ct);

    [HttpPost("apply")]
    public async Task<IActionResult> Apply([Bind(Prefix = "Form")] LeaveForm form, CancellationToken ct)
    {
        var result = await leave.ApplyAsync(UserId, form, ct);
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

    private async Task<IActionResult> ApplyView(LeaveForm form, bool posted, CancellationToken ct)
    {
        var subject = await leave.GetSubjectAsync(UserId, ct);
        if (subject is null)
        {
            return NotFound();
        }

        return View("Apply", new LeaveApplyViewModel
        {
            Form = form,
            Subject = subject,
            Balance = await leave.GetBalanceAsync(UserId, ct),
            Today = DateOnly.FromDateTime(DateTime.Today),
            Missing = await leave.MissingAsync(UserId, ct),
            SaveUrl = Url.Action(nameof(Apply))!,
            BackUrl = Url.Action(nameof(Index))!,
            BackLabel = "Back to my leave requests",
            HasPostedValues = posted,
        });
    }

    // ------------------------------------------------------------------ printing

    /// <summary>The sidebar's Print link: straight to the most recent form, or to Apply when there is none.</summary>
    [HttpGet("print")]
    public async Task<IActionResult> Print(CancellationToken ct)
    {
        if (await leave.LatestIdAsync(UserId, ct) is not int id)
        {
            TempData["Error"] = "You have no leave application to print yet.";
            return RedirectToAction(nameof(Apply));
        }

        return RedirectToAction(nameof(Preview), new { id });
    }

    [HttpGet("{id:int}/preview")]
    public Task<IActionResult> Preview(int id, [FromServices] LeavePrinter printer, CancellationToken ct) =>
        printer.PreviewAsync(this, id, UserId, false, Url.Action(nameof(Index))!, "Back to my leave requests", ct);

    [HttpGet("{id:int}/export")]
    public Task<IActionResult> Export(int id, [FromServices] LeavePrinter printer, CancellationToken ct) =>
        printer.ExportAsync(this, id, UserId, false, ct);
}