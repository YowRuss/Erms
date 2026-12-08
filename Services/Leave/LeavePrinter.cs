using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Services.Leave;

/// <summary>
/// The preview-then-download half of the Leave module, shared by the employee and HR controllers so the
/// two routes cannot drift apart. Access is decided here once: an employee may only print their own.
/// </summary>
public sealed class LeavePrinter(
    ILeaveService leave, LeaveExporter exporter, IFilledFormPreviewService previews,
    IFormTemplateService templates, IAppClock clock)
{
    public const string Scope = "leave";
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public async Task<IActionResult> PreviewAsync(
        Controller c, int id, int viewerId, bool isHrOrAdmin, string backUrl, string backLabel, CancellationToken ct)
    {
        var built = await BuildAsync(id, viewerId, isHrOrAdmin, ct);
        if (built is null)
        {
            return c.NotFound();
        }

        var (workbook, subject, fileName) = built.Value;
        var preview = previews.Create(Scope, workbook, fileName, viewerId,
            (token, key) => c.Url.Action("Media", "LeavePreview", new { token, key })!);

        return c.View("~/Views/Shared/_XlsxPreviewPage.cshtml", new XlsxPreviewViewModel
        {
            Heading = $"Application for Leave · {subject.FullName}",
            Subtitle = "CS Form No. 6 (Revised 2020)",
            Icon = "calendar-check",
            FileName = preview.FileName,
            DownloadUrl = c.Url.Action("Download", "LeavePreview",
                new { token = preview.Token, fallback = c.Url.Action("Export", c.ControllerContext.ActionDescriptor.ControllerName, new { id }) })!,
            BackUrl = backUrl,
            BackLabel = backLabel,
            Preview = preview.Rendered,
            FallbackNote = "The leave form is ready all the same. Use Download Excel to save it.",
        });
    }

    public async Task<IActionResult> ExportAsync(Controller c, int id, int viewerId, bool isHrOrAdmin, CancellationToken ct)
    {
        var built = await BuildAsync(id, viewerId, isHrOrAdmin, ct);
        return built is null ? c.NotFound() : c.File(built.Value.Workbook, ContentType, built.Value.FileName);
    }

    /// <summary>
    /// A made-up application, so HR can see where the signatories land before anyone files a real one.
    /// Nothing is read from or written to the database.
    /// </summary>
    public async Task<IActionResult> SampleAsync(Controller c, int viewerId, string backUrl, string backLabel, CancellationToken ct)
    {
        var subject = new LeaveSubject("DELA CRUZ", "JUANA", "Santos", null,
            "Teacher III", (await templates.GetAsync(FormTemplateService.Leave, ct)).OfficeDepartment, 43_000m);

        var application = new Erms.Models.Entities.LeaveApplication
        {
            OfficeDepartment = subject.OfficeDepartment,
            Position = subject.Position,
            Salary = subject.Salary,
            DateOfFiling = clock.Today,
            LeaveType = LeaveTypes.Vacation,
            LeaveDetails = Erms.Models.Constants.LeaveDetails.WithinPhilippines,
            LeaveDetailsSpecific = "Tuguegarao City",
            DateFrom = clock.Today.AddDays(14),
            DateTo = clock.Today.AddDays(16),
            WorkingDays = 3m,
            Commutation = Commutations.NotRequested,
            DaysWithPay = 3m,
            Status = LeaveStatuses.Approved,
        };

        var workbook = await BuildWorkbookAsync(application, subject, new LeaveBalance(12m, 9m, 0m, 0m), clock.Today, ct);
        var preview = previews.Create(Scope, workbook, "CS_Form_6_sample.xlsx", viewerId,
            (token, key) => c.Url.Action("Media", "LeavePreview", new { token, key })!);

        return c.View("~/Views/Shared/_XlsxPreviewPage.cshtml", new XlsxPreviewViewModel
        {
            Heading = "Sample leave form",
            Subtitle = "CS Form No. 6 (Revised 2020) · made-up details, nothing saved",
            Icon = "calendar-check",
            FileName = preview.FileName,
            DownloadUrl = c.Url.Action("Download", "LeavePreview", new { token = preview.Token })!,
            BackUrl = backUrl,
            BackLabel = backLabel,
            Preview = preview.Rendered,
            FallbackNote = "The sample is ready all the same. Use Download Excel to save it.",
        });
    }

    private async Task<(byte[] Workbook, LeaveSubject Subject, string FileName)?> BuildAsync(
        int id, int viewerId, bool isHrOrAdmin, CancellationToken ct)
    {
        // GetAsync returns null when an employee asks for someone else's application.
        var application = await leave.GetAsync(id, viewerId, isHrOrAdmin, ct);
        if (application is null)
        {
            return null;
        }

        var subject = await leave.GetSubjectAsync(application.UserId, ct);
        if (subject is null)
        {
            return null;
        }

        var balance = await leave.GetBalanceAsync(application.UserId, ct);
        var asOf = application.ReviewedAt is DateTime at ? DateOnly.FromDateTime(clock.ToLocal(at)) : clock.Today;
        return (await BuildWorkbookAsync(application, subject, balance, asOf, ct), subject, LeaveExporter.FileName(subject));
    }

    /// <summary>One place that fetches the template and builds the workbook, so preview, download and sample agree.</summary>
    private async Task<byte[]> BuildWorkbookAsync(
        Erms.Models.Entities.LeaveApplication application, LeaveSubject subject, LeaveBalance balance, DateOnly asOf,
        CancellationToken ct) =>
        exporter.Build(application, subject, balance, asOf, await templates.GetAsync(FormTemplateService.Leave, ct));
}