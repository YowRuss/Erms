using Erms.Models.Constants;
using Erms.Services.Saln;
using Erms.Infrastructure;
using Erms.Models.ViewModels;
using Erms.Services.Accounts;
using Erms.Services.MasterData;
using Erms.Services.Pds;
using Erms.Services.Staff;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// Staff Profiling directory (HR/Admin only). Every employee route is HR-only, so an employee
/// typing another person's id here gets 403; unknown ids get 404.
/// </summary>
[Authorize(Policy = Policies.HrOrAdmin)]
[Route("HR/Employees")]
public sealed class EmployeesController(
    IStaffDirectoryService staff, IPositionService positions, IPdsService pds,
    Erms.Services.Salary.ISalaryService salaries, IAppClock clock) : Controller
{
    private const int PageSize = 15;

    /// <summary>GET /HR/Employees?search=&amp;filter=&amp;sex=&amp;positionId=&amp;page=</summary>
    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] StaffDirectoryQuery query, CancellationToken ct)
    {
        query.Filter = StaffFilters.Normalize(query.Filter);
        query.Sex = query.Sex is SexFilters.Male or SexFilters.Female ? query.Sex : null;

        var (page, counts) = await staff.SearchAsync(query, PageSize, ct);
        var positionOptions = (await positions.ListAllAsync(ct))
            .Select(p => new PositionOption(p.Id, p.PositionName, p.Category, p.SalaryGrade))
            .ToList();

        return View(new StaffDirectoryViewModel
        {
            Query = query,
            ActiveFilter = query.Filter,
            Employees = page,
            AllCount = counts.All,
            TeachingCount = counts.Teaching,
            NonTeachingCount = counts.NonTeaching,
            UnassignedCount = counts.Unassigned,
            IncompletePdsCount = counts.IncompletePds,
            InactiveCount = counts.Inactive,
            Positions = positionOptions,
        });
    }

    /// <summary>Quick action 1: employee profile.</summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var profile = await staff.GetProfileAsync(id, ct);
        if (profile is null)
        {
            return NotFound();
        }

        return View(await ProfileModelAsync(id, profile, null, ct));
    }

    /// <summary>Records a step increment from the profile page, and stays on it.</summary>
    [HttpPost("{id:int}/step")]
    public async Task<IActionResult> Step(
        int id, [Bind(Prefix = "StepForm")] Erms.Services.Salary.StepGrantForm form,
        CancellationToken ct)
    {
        form.UserId = id;
        var result = await salaries.GrantStepAsync(form, User.GetUserId() ?? 0, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Details), new { id });
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        var profile = await staff.GetProfileAsync(id, ct);
        return profile is null ? NotFound() : View(nameof(Details), await ProfileModelAsync(id, profile, form, ct));
    }

    private async Task<StaffProfileViewModel> ProfileModelAsync(
        int id, StaffProfile profile, Erms.Services.Salary.StepGrantForm? posted, CancellationToken ct)
    {
        var history = await salaries.GetHistoryAsync(id, ct);

        return new StaffProfileViewModel
        {
            Profile = profile,
            Salary = await salaries.GetSalaryAsync(id, clock.Today, ct),
            Steps = history,
            StepForm = posted ?? new Erms.Services.Salary.StepGrantForm
            {
                UserId = id,
                // The obvious next entry: one step up, on the date it falls due.
                Step = history is null || history.Rows.Count == 0
                    ? "1"
                    : Math.Min(history.MaxStep, history.Rows[0].Step + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                EffectiveFrom = (history?.NextDueOn ?? clock.Today).ToString("yyyy-MM-dd"),
                Reason = history is null || history.Rows.Count == 0 ? StepReasons.Initial : StepReasons.LengthOfService,
            },
        };
    }

    /// <summary>Quick action 2: Personal Data Sheet (CS Form 212), read-only. ?tab=personal|family|…|page4</summary>
    [HttpGet("{id:int}/pds")]
    public async Task<IActionResult> Pds(int id, string? tab, CancellationToken ct)
    {
        var employee = await staff.GetIdentityAsync(id, ct);
        if (employee is null)
        {
            return NotFound();
        }

        var workspace = await pds.BuildWorkspaceAsync(id, tab, readOnly: true,
            t => Url.Action(nameof(Pds), new { id, tab = t })!,
            kind => Url.Action(nameof(PdsImage), new { id, kind })!,
            ct);

        if (workspace is null)
        {
            return NotFound();
        }

        workspace.ExportUrl = Url.Action(nameof(PdsExport), new { id });
        workspace.PreviewUrl = Url.Action(nameof(PdsPreview), new { id });
        return View(new StaffPdsViewModel { Employee = employee, Workspace = workspace });
    }

    /// <summary>The employee's filled CS Form 212 drawn page by page (like a PDF) before downloading it.</summary>
    [HttpGet("{id:int}/pds/preview")]
    public async Task<IActionResult> PdsPreview(int id, [FromServices] IPdsPreviewService previews, CancellationToken ct)
    {
        var employee = await staff.GetIdentityAsync(id, ct);
        if (employee is null)
        {
            return NotFound();
        }

        var viewer = User.GetUserId() ?? 0;
        var result = await previews.CreateAsync(id, viewer, (token, key) => Url.Action("Media", "PdsPreview", new { token, key })!, ct);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Errors[0].Message;
            return RedirectToAction(nameof(Pds), new { id });
        }

        var preview = result.Value!;
        return View("~/Views/Shared/Pds/Preview.cshtml", new PdsPreviewViewModel
        {
            EmployeeName = employee.FullName,
            FileName = preview.FileName,
            DownloadUrl = Url.Action("Download", "PdsPreview", new { token = preview.Token, fallback = Url.Action(nameof(PdsExport), new { id }) })!,
            BackUrl = Url.Action(nameof(Pds), new { id })!,
            BackLabel = "Back to the employee's PDS",
            Preview = preview.Rendered,
        });
    }

    /// <summary>The employee's PDS filled into the official CS Form No. 212 (Revised 2026) workbook.</summary>
    [HttpGet("{id:int}/pds/export")]
    public async Task<IActionResult> PdsExport(int id, [FromServices] IPdsExcelExporter exporter, CancellationToken ct)
    {
        if (await staff.GetIdentityAsync(id, ct) is null)
        {
            return NotFound();
        }

        var result = await exporter.ExportAsync(id, ct);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Message;
            return RedirectToAction(nameof(Pds), new { id });
        }

        return File(result.Value!.Content, PdsExportFile.ContentType, result.Value.FileName);
    }

    /// <summary>PDS Page 4 images (passport photo, right thumbmark, signature).</summary>
    [HttpGet("{id:int}/pds/image/{kind}")]
    public async Task<IActionResult> PdsImage(int id, string kind, CancellationToken ct)
    {
        if (await staff.GetIdentityAsync(id, ct) is null)
        {
            return NotFound();
        }

        var image = await pds.GetImageAsync(id, kind, ct);
        return image is { } i ? File(i.Bytes, i.ContentType) : NotFound();
    }

    /// <summary>Quick action 3: Statement of Assets, Liabilities and Net Worth.</summary>
    [HttpGet("{id:int}/saln")]
    public async Task<IActionResult> Saln(int id, CancellationToken ct)
    {
        var employee = await staff.GetIdentityAsync(id, ct);
        if (employee is null)
        {
            return NotFound();
        }

        return View(new StaffSalnViewModel { Employee = employee, Filings = await staff.GetSalnFilingsAsync(id, ct) });
    }

    /// <summary>One SALN, read-only, laid out like the 2025 SALN Form.</summary>
    [HttpGet("{id:int}/saln/{salnId:int}")]
    public async Task<IActionResult> SalnView(int id, int salnId, [FromServices] ISalnService salns, CancellationToken ct)
    {
        var employee = await staff.GetIdentityAsync(id, ct);
        var saln = employee is null ? null : await salns.GetAsync(salnId, id, ct);
        if (employee is null || saln is null)
        {
            return NotFound();
        }

        var declarant = await salns.GetDeclarantAsync(id, ct)
            ?? new SalnDeclarant(employee.LastName, employee.FirstName, null, employee.Suffix);
        return View(new SalnEditViewModel
        {
            SalnId = saln.Id,
            Form = salns.ToForm(saln),
            Declarant = declarant,
            Status = saln.Status,
            ReadOnly = true,
            SubmittedAt = saln.SubmittedAt,
            UpdatedAt = saln.UpdatedAt,
            Missing = saln.Status == SalnStatuses.Draft ? salns.Missing(saln) : [],
            PreviewUrl = Url.Action(nameof(SalnPreview), new { id, salnId })!,
            BackUrl = Url.Action(nameof(Saln), new { id })!,
            BackLabel = "All SALN filings",
            ReturnUrl = saln.Status == SalnStatuses.Submitted ? Url.Action(nameof(SalnReturn), new { id, salnId }) : null,
            Employee = employee,
        });
    }

    /// <summary>The employee's filled SALN drawn like the printed form, before downloading the Word file.</summary>
    [HttpGet("{id:int}/saln/{salnId:int}/preview")]
    public async Task<IActionResult> SalnPreview(int id, int salnId, [FromServices] ISalnService salns, CancellationToken ct)
    {
        var saln = await salns.GetAsync(salnId, id, ct);
        var declarant = saln is null ? null : await salns.GetDeclarantAsync(id, ct);
        if (saln is null || declarant is null)
        {
            return NotFound();
        }

        return View("~/Views/Shared/Saln/Preview.cshtml", new SalnPreviewViewModel
        {
            Saln = saln,
            Declarant = declarant,
            FileName = SalnWordExporter.FileName(saln, declarant),
            DownloadUrl = Url.Action(nameof(SalnExport), new { id, salnId })!,
            BackUrl = Url.Action(nameof(SalnView), new { id, salnId })!,
            BackLabel = "Back to the employee's SALN",
        });
    }

    /// <summary>The employee's SALN written into the 2025 SALN Form (Word).</summary>
    [HttpGet("{id:int}/saln/{salnId:int}/export")]
    public async Task<IActionResult> SalnExport(int id, int salnId, [FromServices] ISalnService salns, [FromServices] ISalnWordExporter exporter, CancellationToken ct)
    {
        if (await salns.GetAsync(salnId, id, ct) is null)
        {
            return NotFound();
        }

        var result = await exporter.ExportAsync(salnId, id, ct);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Errors[0].Message;
            return RedirectToAction(nameof(SalnView), new { id, salnId });
        }

        return File(result.Value!.Content, SalnExportFile.ContentType, result.Value.FileName);
    }

    /// <summary>Sends a submitted SALN back to the employee as a draft so they can correct it.</summary>
    [HttpPost("{id:int}/saln/{salnId:int}/return")]
    public async Task<IActionResult> SalnReturn(int id, int salnId, [FromServices] ISalnService salns, CancellationToken ct)
    {
        var result = await salns.ReturnAsync(id, salnId, ct);
        if (!result.Succeeded && await salns.GetAsync(salnId, id, ct) is null)
        {
            return NotFound();
        }

        if (result.Succeeded) TempData["Success"] = result.Message;
        else TempData["Error"] = result.Errors[0].Message;
        return RedirectToAction(nameof(SalnView), new { id, salnId });
    }

    /// <summary>Quick action 4: the employee's Service Record, which HR fills in here.</summary>
    [HttpGet("{id:int}/service-record")]
    public async Task<IActionResult> ServiceRecord(int id, [FromServices] IServiceRecordService records, CancellationToken ct)
    {
        var model = await ServiceRecordModelAsync(id, records, null, ct);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost("{id:int}/service-record")]
    public async Task<IActionResult> SaveServiceRecord(int id, ServiceRecordForm form,
        [FromServices] IServiceRecordService records, CancellationToken ct)
    {
        var result = await records.SaveAsync(id, form, ct);
        if (!result.Succeeded)
        {
            var model = await ServiceRecordModelAsync(id, records, form, ct);
            if (model is null)
            {
                return NotFound();
            }

            ModelState.Clear();
            ModelState.AddServiceErrors(result);
            return View(nameof(ServiceRecord), model);
        }

        TempData["Success"] = result.Message;
        return RedirectToAction(nameof(ServiceRecord), new { id });
    }

    /// <summary>The employee's filled Service Record drawn like the printed form, before downloading it.</summary>
    [HttpGet("{id:int}/service-record/preview")]
    public async Task<IActionResult> ServiceRecordPreview(int id, [FromServices] IServiceRecordService records,
        [FromServices] IServiceRecordPreviewService previews, CancellationToken ct)
    {
        var subject = await records.GetSubjectAsync(id, ct);
        if (subject is null || await staff.GetIdentityAsync(id, ct) is null)
        {
            return NotFound();
        }

        var back = Url.Action(nameof(ServiceRecord), new { id })!;
        var preview = await previews.CreateAsync(id, User.GetUserId() ?? 0, (token, key) =>
            Url.Action("Media", "ServiceRecordPreview", new { token, key })!, ct);
        if (!preview.Succeeded || preview.Value is null)
        {
            TempData["Error"] = preview.Errors[0].Message;
            return LocalRedirect(back);
        }

        return View("~/Views/Shared/ServiceRecord/Preview.cshtml", new ServiceRecordPreviewViewModel
        {
            Heading = $"Service Record · {subject.FullName}",
            Subtitle = "DepEd Service Record",
            FileName = preview.Value.FileName,
            DownloadUrl = Url.Action("Download", "ServiceRecordPreview",
                new { token = preview.Value.Token, fallback = Url.Action(nameof(ServiceRecordExport), new { id }) })!,
            BackUrl = back,
            BackLabel = "Back to the Service Record",
            Preview = preview.Value.Rendered,
        });
    }

    /// <summary>The employee's Service Record workbook, straight from a fresh export.</summary>
    [HttpGet("{id:int}/service-record/export")]
    public async Task<IActionResult> ServiceRecordExport(int id, [FromServices] IServiceRecordExporter exporter, CancellationToken ct)
    {
        var result = await exporter.ExportAsync(id, ct);
        if (!result.Succeeded || result.Value is null)
        {
            if (await staff.GetIdentityAsync(id, ct) is null)
            {
                return NotFound();
            }

            TempData["Error"] = result.Errors[0].Message;
            return RedirectToAction(nameof(ServiceRecord), new { id });
        }

        return File(result.Value.Content, ServiceRecordFile.ContentType, result.Value.FileName);
    }

    private async Task<ServiceRecordEditViewModel?> ServiceRecordModelAsync(int id, IServiceRecordService records,
        ServiceRecordForm? posted, CancellationToken ct)
    {
        var employee = await staff.GetIdentityAsync(id, ct);
        var saved = employee is null ? null : await records.GetFormAsync(id, ct);
        var subject = saved is null ? null : await records.GetSubjectAsync(id, ct);
        if (employee is null || saved is null || subject is null)
        {
            return null;
        }

        var form = posted ?? saved;
        return new ServiceRecordEditViewModel
        {
            Form = form,
            Subject = subject,
            ReadOnly = false,
            UpdatedAt = await records.LastUpdatedAsync(id, ct),
            Missing = records.Missing(subject, await records.GetTemplateAsync(ct), form.Rows.Count),
            Positions = await records.ListPositionsAsync(ct),
            PreviewUrl = Url.Action(nameof(ServiceRecordPreview), new { id })!,
            BackUrl = Url.Action(nameof(Details), new { id })!,
            BackLabel = "Employee profile",
            SaveUrl = Url.Action(nameof(SaveServiceRecord), new { id }),
            TemplateUrl = Url.Action("Index", "ServiceRecordTemplate"),
            HasPostedValues = posted is not null,
            Employee = employee,
        };
    }

    /// <summary>Profile photo (Users.ProfileImage); the directory shows initials when there is none.</summary>
    [HttpGet("{id:int}/photo")]
    public async Task<IActionResult> Photo(int id, CancellationToken ct)
    {
        var photo = await staff.GetPhotoAsync(id, ct);
        return photo is { } p ? File(p.Bytes, p.ContentType) : NotFound();
    }
}