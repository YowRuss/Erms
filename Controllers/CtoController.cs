using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Cto;
using Erms.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Module 7, HR side: the queue of CTO applications, the whole record, the approve/disapprove action
/// that spends compensatory overtime credits, and the ledger where those credits are earned.
/// </summary>
[Authorize(Policy = Policies.HrOrAdmin)]
[Route("HR/Cto")]
public sealed class CtoController(ICtoService cto, ILeaveService leave) : Controller
{
    private int UserId => User.GetUserId() ?? throw new InvalidOperationException("Signed-in user has no id.");

    // ------------------------------------------------------------------ the queue and the record

    [HttpGet("pending")]
    public async Task<IActionResult> Pending([FromQuery] CtoQuery query, CancellationToken ct)
    {
        query.Status = LeaveStatuses.Pending;
        return View("Index", await ListAsync(query,
            "CTO approvals",
            "Applications waiting on a decision. Approving one spends the employee's compensatory overtime credits.",
            ct));
    }

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] CtoQuery query, CancellationToken ct) =>
        View(await ListAsync(query,
            "CTO records",
            "Every CTO application on file. Filter by status, then open one to print HRDS-PAD Form No. 08.",
            ct));

    /// <summary>The sidebar's Print link: approved applications, ready to print.</summary>
    [HttpGet("print")]
    public async Task<IActionResult> Print([FromQuery] CtoQuery query, CancellationToken ct)
    {
        query.Status = LeaveStatuses.Approved;
        return View("Index", await ListAsync(query,
            "CTO forms to print",
            "Approved applications. Open one to preview HRDS-PAD Form No. 08, then print it or save it as PDF.",
            ct));
    }

    private async Task<CtoIndexViewModel> ListAsync(CtoQuery query, string heading, string intro, CancellationToken ct) =>
        new()
        {
            Results = await cto.ListAsync(query, null, ct),
            Query = query,
            Heading = heading,
            Intro = intro,
            ShowEmployee = true,
            CanReview = true,
            ApplyUrl = null,
            PageUrl = page => Url.Action(nameof(Index), new { query.Search, query.Status, page })!,
            PreviewUrl = id => Url.Action(nameof(Preview), new { id })!,
            ReviewUrl = id => Url.Action(nameof(Review), new { id })!,
        };

    // ------------------------------------------------------------------ one application

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Review(int id, CancellationToken ct)
    {
        var model = await ReviewModelAsync(id, ct);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost("{id:int}/decision")]
    public async Task<IActionResult> Decision(int id, [Bind(Prefix = "Decision")] CtoDecisionForm decision, CancellationToken ct)
    {
        var result = await cto.DecideAsync(id, UserId, decision, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Pending));
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        var model = await ReviewModelAsync(id, ct);
        return model is null ? NotFound() : View("Review", model);
    }

    private async Task<CtoReviewViewModel?> ReviewModelAsync(int id, CancellationToken ct)
    {
        var application = await cto.GetAsync(id, UserId, true, ct);
        if (application is null)
        {
            return null;
        }

        var subject = await leave.GetSubjectAsync(application.UserId, ct);
        if (subject is null)
        {
            return null;
        }

        var reviewer = application.ReviewedById is int reviewedBy
            ? (await leave.GetSubjectAsync(reviewedBy, ct))?.FullName
            : null;

        return new CtoReviewViewModel
        {
            Id = application.Id,
            Subject = subject,
            Form = new CtoForm
            {
                Id = application.Id,
                DateFrom = application.DateFrom.ToString("yyyy-MM-dd"),
                DateTo = application.DateTo.ToString("yyyy-MM-dd"),
                HoursUsed = application.HoursUsed.ToString("0.##"),
                Purpose = application.Purpose,
                InclusiveDates = application.InclusiveDates,
            },
            Balance = await cto.GetBalanceAsync(application.UserId, ct),
            Status = application.Status,
            DateOfFiling = application.DateOfFiling,
            HoursUsed = application.HoursUsed,
            BalanceBefore = application.BalanceBefore,
            BalanceAfter = application.BalanceAfter,
            HrRemarks = application.HrRemarks,
            ReviewedBy = reviewer,
            ReviewedAt = application.ReviewedAt,
            DecisionUrl = Url.Action(nameof(Decision), new { id })!,
            PreviewUrl = Url.Action(nameof(Preview), new { id })!,
            BackUrl = Url.Action(nameof(Pending))!,
            BackLabel = "Back to CTO approvals",
        };
    }

    // ------------------------------------------------------------------ the COC ledger

    [HttpGet("credits/{userId:int}")]
    public async Task<IActionResult> Credits(int userId, CancellationToken ct)
    {
        var model = await CreditsModelAsync(userId, new CtoCreditForm { UserId = userId }, ct);
        return model is null ? NotFound() : View(model);
    }

    /// <summary>HR records overtime rendered; this is the only way credits come in.</summary>
    [HttpPost("credits/{userId:int}")]
    public async Task<IActionResult> Credits(int userId, [Bind(Prefix = "Form")] CtoCreditForm form, CancellationToken ct)
    {
        // The route owns the employee id, so a posted one cannot move credits to another account.
        form.UserId = userId;

        var result = await cto.AddCreditAsync(form, UserId, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Credits), new { userId });
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        var model = await CreditsModelAsync(userId, form, ct);
        return model is null ? NotFound() : View(model);
    }

    private async Task<CtoCreditsViewModel?> CreditsModelAsync(int userId, CtoCreditForm form, CancellationToken ct)
    {
        var subject = await leave.GetSubjectAsync(userId, ct);
        if (subject is null)
        {
            return null;
        }

        return new CtoCreditsViewModel
        {
            UserId = userId,
            Subject = subject,
            Balance = await cto.GetBalanceAsync(userId, ct),
            Ledger = await cto.LedgerAsync(userId, ct),
            Form = form,
            AddUrl = Url.Action(nameof(Credits), new { userId })!,
            BackUrl = Url.Action(nameof(Index))!,
            BackLabel = "Back to CTO records",
        };
    }

    // ------------------------------------------------------------------ printing

    [HttpGet("{id:int}/preview")]
    public Task<IActionResult> Preview(int id, [FromServices] CtoPrinter printer, CancellationToken ct) =>
        printer.PreviewAsync(this, id, UserId, true, Url.Action(nameof(Review), new { id })!, "Back to the application", ct);

    [HttpGet("{id:int}/export")]
    public Task<IActionResult> Export(int id, [FromServices] CtoPrinter printer, CancellationToken ct) =>
        printer.ExportAsync(this, id, UserId, true, ct);
}