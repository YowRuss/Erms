using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Module 6, HR side: the queue of leave applications waiting on a decision, the whole record of
/// decided ones, and the approve/disapprove action that debits leave credits.
/// </summary>
[Authorize(Policy = Policies.HrOrAdmin)]
[Route("HR/Leave")]
public sealed class LeaveController(ILeaveService leave) : Controller
{
    private int UserId => User.GetUserId() ?? throw new InvalidOperationException("Signed-in user has no id.");

    // ------------------------------------------------------------------ the queue and the record

    [HttpGet("pending")]
    public async Task<IActionResult> Pending([FromQuery] LeaveQuery query, CancellationToken ct)
    {
        query.Status = LeaveStatuses.Pending;
        return View("Index", await ListAsync(query,
            "Leave approvals",
            "Applications waiting on a decision. Approving one takes the paid days out of the employee's credits.",
            ct));
    }

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] LeaveQuery query, CancellationToken ct) =>
        View(await ListAsync(query,
            "Leave records",
            "Every leave application on file. Filter by status or leave type, then open one to print CS Form No. 6.",
            ct));

    /// <summary>The sidebar's Print link: approved applications, ready to print.</summary>
    [HttpGet("print")]
    public async Task<IActionResult> Print([FromQuery] LeaveQuery query, CancellationToken ct)
    {
        query.Status = LeaveStatuses.Approved;
        return View("Index", await ListAsync(query,
            "Leave forms to print",
            "Approved applications. Open one to preview CS Form No. 6, then print it or save it as PDF.",
            ct));
    }

    private async Task<LeaveIndexViewModel> ListAsync(LeaveQuery query, string heading, string intro, CancellationToken ct) =>
        new()
        {
            Results = await leave.ListAsync(query, null, ct),
            Query = query,
            Heading = heading,
            Intro = intro,
            ShowEmployee = true,
            CanReview = true,
            ApplyUrl = null,
            PageUrl = page => Url.Action(nameof(Index), new { query.Search, query.Status, query.LeaveType, page })!,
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
    public async Task<IActionResult> Decision(int id, [Bind(Prefix = "Decision")] LeaveDecisionForm decision, CancellationToken ct)
    {
        var result = await leave.DecideAsync(id, UserId, decision, ct);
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

    private async Task<LeaveReviewViewModel?> ReviewModelAsync(int id, CancellationToken ct)
    {
        var application = await leave.GetAsync(id, UserId, true, ct);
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

        return new LeaveReviewViewModel
        {
            Id = application.Id,
            Subject = subject,
            Form = new LeaveForm
            {
                Id = application.Id,
                LeaveType = application.LeaveType,
                LeaveTypeOthers = application.LeaveTypeOthers,
                LeaveDetails = application.LeaveDetails,
                LeaveDetailsSpecific = application.LeaveDetailsSpecific,
                DateFrom = application.DateFrom.ToString("yyyy-MM-dd"),
                DateTo = application.DateTo.ToString("yyyy-MM-dd"),
                WorkingDays = application.WorkingDays.ToString("0.##"),
                Commutation = application.Commutation,
                InclusiveDates = application.InclusiveDates,
            },
            Balance = await leave.GetBalanceAsync(application.UserId, ct),
            Status = application.Status,
            DateOfFiling = application.DateOfFiling,
            Salary = application.Salary,
            SalaryGrade = application.SalaryGrade,
            SalaryStep = application.SalaryStep,
            SalaryAsOf = application.SalaryAsOf,
            SalarySpansIncrement = application.SalarySpansIncrement,
            DaysWithPay = application.DaysWithPay,
            DaysWithoutPay = application.DaysWithoutPay,
            HrRemarks = application.HrRemarks,
            ReviewedBy = reviewer,
            ReviewedAt = application.ReviewedAt,
            DecisionUrl = Url.Action(nameof(Decision), new { id })!,
            PreviewUrl = Url.Action(nameof(Preview), new { id })!,
            BackUrl = Url.Action(nameof(Pending))!,
            BackLabel = "Back to leave approvals",
        };
    }

    // ------------------------------------------------------------------ printing

    [HttpGet("{id:int}/preview")]
    public Task<IActionResult> Preview(int id, [FromServices] LeavePrinter printer, CancellationToken ct) =>
        printer.PreviewAsync(this, id, UserId, true, Url.Action(nameof(Review), new { id })!, "Back to the application", ct);

    [HttpGet("{id:int}/export")]
    public Task<IActionResult> Export(int id, [FromServices] LeavePrinter printer, CancellationToken ct) =>
        printer.ExportAsync(this, id, UserId, true, ct);
}