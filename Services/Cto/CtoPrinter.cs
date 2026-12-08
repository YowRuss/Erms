using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Leave;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Services.Cto;

/// <summary>
/// The preview-then-download half of the CTO module, shared by the employee and HR controllers so the
/// two routes cannot drift apart. Access is decided here once: an employee may only print their own.
/// </summary>
public sealed class CtoPrinter(
    ICtoService cto, ILeaveService leave, CtoExporter exporter, IFilledFormPreviewService previews,
    IFormTemplateService templates, IAppClock clock)
{
    public const string Scope = "cto";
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
            (token, key) => c.Url.Action("Media", "CtoPreview", new { token, key })!);

        return c.View("~/Views/Shared/_XlsxPreviewPage.cshtml", new XlsxPreviewViewModel
        {
            Heading = $"Application for CTO · {subject.FullName}",
            Subtitle = "HRDS-PAD Form No. 08 (Revised, January 2015)",
            Icon = "clock",
            FileName = preview.FileName,
            DownloadUrl = c.Url.Action("Download", "CtoPreview",
                new { token = preview.Token, fallback = c.Url.Action("Export", c.ControllerContext.ActionDescriptor.ControllerName, new { id }) })!,
            BackUrl = backUrl,
            BackLabel = backLabel,
            Preview = preview.Rendered,
            FallbackNote = "The CTO form is ready all the same. Use Download Excel to save it.",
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
        var template = await templates.GetAsync(FormTemplateService.Cto, ct);
        var subject = new LeaveSubject("DELA CRUZ", "JUANA", "Santos", null,
            "Teacher III", template.OfficeDepartment, 43_000m);

        var application = new Erms.Models.Entities.CtoApplication
        {
            OfficeDepartment = subject.OfficeDepartment,
            Position = subject.Position,
            DateOfFiling = clock.Today,
            DateFrom = clock.Today.AddDays(14),
            DateTo = clock.Today.AddDays(14),
            HoursUsed = 8m,
            DaysApplied = 1m,
            Purpose = "Medical check-up",
            BalanceBefore = 16m,
            BalanceAfter = 8m,
            Status = LeaveStatuses.Approved,
        };

        var workbook = exporter.Build(application, subject, clock.Today, template);
        var preview = previews.Create(Scope, workbook, "CTO_Form_sample.xlsx", viewerId,
            (token, key) => c.Url.Action("Media", "CtoPreview", new { token, key })!);

        return c.View("~/Views/Shared/_XlsxPreviewPage.cshtml", new XlsxPreviewViewModel
        {
            Heading = "Sample CTO form",
            Subtitle = "HRDS-PAD Form No. 08 · made-up details, nothing saved",
            Icon = "clock",
            FileName = preview.FileName,
            DownloadUrl = c.Url.Action("Download", "CtoPreview", new { token = preview.Token })!,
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
        var application = await cto.GetAsync(id, viewerId, isHrOrAdmin, ct);
        if (application is null)
        {
            return null;
        }

        var subject = await leave.GetSubjectAsync(application.UserId, ct);
        if (subject is null)
        {
            return null;
        }

        var asOf = application.ReviewedAt is DateTime at ? DateOnly.FromDateTime(clock.ToLocal(at)) : clock.Today;
        var template = await templates.GetAsync(FormTemplateService.Cto, ct);
        return (exporter.Build(application, subject, asOf, template), subject, CtoExporter.FileName(subject));
    }
}