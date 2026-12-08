using Erms.Models.Entities;
using Erms.Services.Pds;

namespace Erms.Models.ViewModels;

public sealed record CountryOption(int Id, string Name);

/// <summary>The PDF-style preview of the filled CS Form 212 shown before downloading it.</summary>
public sealed class PdsPreviewViewModel
{
    public required string EmployeeName { get; init; }
    public required string FileName { get; init; }
    public required string DownloadUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }
    public required Services.Common.XlsxPreviewResult Preview { get; init; }
    public XlsxPreviewViewModel ToPreviewPage() => new()
    {
        Heading = $"Personal Data Sheet · {EmployeeName}",
        Subtitle = "CS Form 212 (Revised 2026)",
        Icon = "file-user",
        FileName = FileName,
        DownloadUrl = DownloadUrl,
        BackUrl = BackUrl,
        BackLabel = BackLabel,
        Preview = Preview,
        FallbackNote = "Your PDS file is ready all the same. Use Download Excel to save it.",
    };
}




/// <summary>
/// The tabbed CS Form 212 page. The employee edits it at /My/Pds; HR/Admin see the same layout read-only.
/// After a failed save the posted values are re-shown instead of the saved ones.
/// </summary>
public sealed class PdsWorkspaceViewModel
{
    public required PdsData Data { get; init; }
    public required PdsEvaluation Evaluation { get; init; }
    public required PdsTab ActiveTab { get; init; }
    public bool ReadOnly { get; init; }
    public required IReadOnlyList<CountryOption> Countries { get; init; }

    /// <summary>tab key → URL of that tab.</summary>
    public required Func<string, string> TabUrl { get; init; }

    /// <summary>photo / thumbmark / signature → image URL.</summary>
    public required Func<string, string> ImageUrl { get; init; }

    /// <summary>Download of the filled-in CS Form 212 workbook (null hides the button).</summary>
    public string? ExportUrl { get; set; }
    /// <summary>Print preview of the filled-in form; the Download button opens it first.</summary>
    public string? PreviewUrl { get; set; }

    public Dictionary<string, IReadOnlyDictionary<string, string?>> PostedGroups { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>> PostedLists { get; } = new(StringComparer.Ordinal);
    public bool? PostedSameAsResidential { get; set; }

    public bool HasPostedValues => PostedGroups.Count > 0 || PostedLists.Count > 0;

    private IReadOnlyDictionary<int, string>? _countryNames;
    public IReadOnlyDictionary<int, string> CountryNames => _countryNames ??= Countries.ToDictionary(c => c.Id, c => c.Name);

    public PdsTabState TabState(string key) =>
        Evaluation.Tabs.TryGetValue(key, out var state) ? state : new PdsTabState(Services.Staff.ChecklistState.Optional, "");

    /// <summary>Input value for a single-value field: posted value after a failed save, else the saved one.</summary>
    public string? Value(string prefix, object? entity, PdsField field) =>
        PostedGroups.TryGetValue(prefix, out var posted)
            ? posted.GetValueOrDefault(field.Name)
            : PdsBinder.Format(entity, field);

    /// <summary>Permanent address checkbox: ticked when it matches the residential address (or both are blank).</summary>
    public bool SameAsResidential
    {
        get
        {
            if (PostedSameAsResidential is bool posted)
            {
                return posted;
            }

            var p = Data.Personal;
            return Same(p.ResHouseNo, p.PermHouseNo) && Same(p.ResStreet, p.PermStreet) && Same(p.ResSubdivision, p.PermSubdivision)
                && Same(p.ResRegion, p.PermRegion) && Same(p.ResProvince, p.PermProvince) && Same(p.ResCity, p.PermCity)
                && Same(p.ResBarangay, p.PermBarangay) && Same(p.ResZipcode, p.PermZipcode);

            static bool Same(string? a, string? b) =>
                string.Equals(string.IsNullOrWhiteSpace(a) ? null : a.Trim(), string.IsNullOrWhiteSpace(b) ? null : b.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Rows of a list section as form values (Id and SchoolId included).</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, string?>> Rows(PdsListSection section)
    {
        if (PostedLists.TryGetValue(section.Key, out var posted))
        {
            return posted;
        }

        return Data.Rows(section.Key).Select(row =>
        {
            var values = section.Fields.ToDictionary(f => f.Name, f => PdsBinder.Format(row, f), StringComparer.Ordinal);
            values["Id"] = row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (row is PdsEducation education)
            {
                values["SchoolId"] = education.SchoolId?.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return (IReadOnlyDictionary<string, string?>)values;
        }).ToList();
    }

    public string? QuestionAnswer(string field) =>
        PostedGroups.TryGetValue("Questions", out var posted)
            ? posted.GetValueOrDefault(field)
            : Data.Questions is null ? null : PdsBinder.Format(Data.Questions, new PdsField(field, field) { Type = PdsFieldType.YesNo });
}

/// <summary>One input (or read-only value box). <see cref="Name"/> is the posted key, e.g. Rows[0][Level].</summary>
public sealed record PdsFieldModel(PdsField Field, string Name, string? Value, bool ReadOnly, IReadOnlyList<CountryOption> Countries)
{
    /// <summary>Hidden companion input (the DepEd School ID behind a school name).</summary>
    public string? ExtraName { get; init; }
    public string? ExtraValue { get; init; }
    public IReadOnlyDictionary<int, string>? CountryNames { get; init; }

    /// <summary>Small italic caption under a form-style box (e.g. "House/Block/Lot No.").</summary>
    public string? Caption { get; init; }

    public string Id => Name.Replace('[', '_').Replace(']', '_').TrimEnd('_');
}

public sealed record PdsGroupModel(PdsWorkspaceViewModel Workspace, PdsGroup Group, object? Entity);

public sealed record PdsListModel(PdsWorkspaceViewModel Workspace, PdsListSection Section);

/// <summary><see cref="Index"/> is a number, or "__index__" inside the add-row template.</summary>
public sealed record PdsListRowModel(PdsWorkspaceViewModel Workspace, PdsListSection Section, string Index, int Number, IReadOnlyDictionary<string, string?> Values);