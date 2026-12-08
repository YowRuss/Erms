using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.Common;

public interface IFormTemplateService
{
    /// <summary>The saved signatories for a form, or the school's own as shipped with the template.</summary>
    Task<OfficialFormTemplate> GetAsync(string formKey, CancellationToken ct = default);

    Task<ServiceResult> SaveAsync(string formKey, FormTemplateForm form, int? editorId, CancellationToken ct = default);
}

/// <summary>
/// Who signs an official form. One row per form, so the Leave and CTO pages never overwrite each
/// other; until a row is saved the defaults below reproduce the template exactly as the school sent it.
/// </summary>
public sealed class FormTemplateService(ErmsDbContext db, IAppClock clock) : IFormTemplateService
{
    public const string Leave = "LEAVE";
    public const string Cto = "CTO";

    public static readonly string[] Keys = [Leave, Cto];

    public async Task<OfficialFormTemplate> GetAsync(string formKey, CancellationToken ct = default) =>
        await db.OfficialFormTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.FormKey == formKey, ct)
        ?? Defaults(formKey);

    /// <summary>Exactly what the CNHS workbook prints, so an untouched system behaves as it always has.</summary>
    public static OfficialFormTemplate Defaults(string formKey) => new()
    {
        FormKey = formKey,
        OfficeDepartment = "Cagayan National High School",
        CertifierName = "RHEA MARIE A. ASUNCION",
        CertifierPosition = "Administrative Officer IV",
        RecommenderName = "EDUARDO C. DELA ROSA",
        RecommenderPosition = "School Principal III",
        ApproverShortName = "ATTY. JEREMY JONES B. MARAMAG",
        ApproverShortPosition = "Attorney III\nOfficer-in-Charge\nOffice of the Assistant Schools Division Superintendent",
        ApproverLongName = "JONATHAN A. FRONDA, PhD, CESO VI",
        ApproverLongPosition = "Assistant Schools Division Superintendent\nOfficer-in-Charge\nOffice of the Schools Division Superintendent",
    };

    public async Task<ServiceResult> SaveAsync(string formKey, FormTemplateForm form, int? editorId, CancellationToken ct = default)
    {
        if (!Keys.Contains(formKey))
        {
            return ServiceResult.Fail("Unknown form.");
        }

        var errors = new List<FieldError>();

        // Every signatory is required: a blank one would print an empty signature line on an official form.
        var required = new (string Field, string? Value, string Label)[]
        {
            ("Form.CertifierName", form.CertifierName, "the name of whoever certifies the credits"),
            ("Form.CertifierPosition", form.CertifierPosition, "that person's position"),
            ("Form.RecommenderName", form.RecommenderName, "the name of whoever recommends approval"),
            ("Form.RecommenderPosition", form.RecommenderPosition, "that person's position"),
            ("Form.ApproverShortName", form.ApproverShortName, "the name of whoever approves five days or less"),
            ("Form.ApproverShortPosition", form.ApproverShortPosition, "that approver's position"),
            ("Form.ApproverLongName", form.ApproverLongName, "the name of whoever approves beyond five days"),
            ("Form.ApproverLongPosition", form.ApproverLongPosition, "that approver's position"),
        };

        foreach (var (field, value, label) in required)
        {
            if (NameText.Clean(value) is null)
            {
                errors.Add(new FieldError(field, $"Enter {label}."));
            }
        }

        foreach (var (field, value) in new[]
                 {
                     ("Form.ApproverShortPosition", form.ApproverShortPosition),
                     ("Form.ApproverLongPosition", form.ApproverLongPosition),
                 })
        {
            if (Lines(value).Count > MaxPositionLines)
            {
                errors.Add(new FieldError(field, $"The signature block holds at most {MaxPositionLines} lines."));
            }
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        var template = await db.OfficialFormTemplates.FirstOrDefaultAsync(t => t.FormKey == formKey, ct);
        if (template is null)
        {
            template = new OfficialFormTemplate { FormKey = formKey };
            db.OfficialFormTemplates.Add(template);
        }

        template.OfficeDepartment = NameText.Clean(form.OfficeDepartment);
        template.CertifierName = NameText.Clean(form.CertifierName);
        template.CertifierPosition = NameText.Clean(form.CertifierPosition);
        template.RecommenderName = NameText.Clean(form.RecommenderName);
        template.RecommenderPosition = NameText.Clean(form.RecommenderPosition);
        template.ApproverShortName = NameText.Clean(form.ApproverShortName);
        template.ApproverShortPosition = Block(form.ApproverShortPosition);
        template.ApproverLongName = NameText.Clean(form.ApproverLongName);
        template.ApproverLongPosition = Block(form.ApproverLongPosition);
        template.UpdatedById = editorId;
        template.UpdatedAt = clock.UtcNow;

        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Signatories saved. They appear on every form printed from now on.");
    }

    /// <summary>The signature block is a few short lines; more than this would run off the form.</summary>
    public const int MaxPositionLines = 4;

    /// <summary>Splits a multi-line box into its lines, dropping blanks. NameText.Clean would flatten the newlines.</summary>
    public static IReadOnlyList<string> Lines(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : [.. value.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    private static string? Block(string? value) => Lines(value) is { Count: > 0 } lines ? string.Join("\n", lines) : null;
}