using Erms.Models.Constants;
using Erms.Services.Common;

namespace Erms.Models.ViewModels;

/// <summary>Model for Views/Shared/_Pagination.cshtml.</summary>
public sealed record PagerModel(int Page, int TotalPages, int TotalCount, int FirstItem, int LastItem, Func<int, string> PageUrl)
{
    public static PagerModel From<T>(PagedResult<T> result, Func<int, string> pageUrl) =>
        new(result.Page, result.TotalPages, result.TotalCount, result.FirstItemNumber, result.LastItemNumber, pageUrl);

    /// <summary>Page numbers to show, with null for an ellipsis gap.</summary>
    public IEnumerable<int?> Window()
    {
        var pages = new SortedSet<int> { 1, TotalPages, Page - 1, Page, Page + 1 };
        int? previous = null;
        foreach (var p in pages.Where(p => p >= 1 && p <= TotalPages))
        {
            if (previous is not null && p - previous > 1)
            {
                yield return null;
            }

            yield return p;
            previous = p;
        }
    }
}

/// <summary>Tailwind badge classes shared by list views.</summary>
public static class Badges
{
    public const string Base = "inline-flex items-center gap-1 rounded-full px-2.5 py-0.5 text-xs font-medium ring-1 ring-inset";

    /// <summary>PENDING / APPROVED / DISAPPROVED, shared by the Leave and CTO lists.</summary>
    public static string ForRequestStatus(string status) => status switch
    {
        LeaveStatuses.Approved => $"{Base} bg-emerald-50 text-emerald-700 ring-emerald-600/20",
        LeaveStatuses.Disapproved => $"{Base} bg-rose-50 text-rose-700 ring-rose-600/20",
        _ => $"{Base} bg-amber-50 text-amber-800 ring-amber-600/20",
    };    /// <summary>PENDING / APPROVED / DISAPPROVED, shared by the Leave and CTO lists.</summary>
  

    public static string ForCategory(string category) => category == PositionCategories.Teaching
        ? $"{Base} bg-emerald-50 text-emerald-700 ring-emerald-600/20"
        : $"{Base} bg-sky-50 text-sky-700 ring-sky-600/20";

    public static string ForHolidayType(string type) => type switch
    {
        HolidayTypes.Regular => $"{Base} bg-rose-50 text-rose-700 ring-rose-600/20",
        HolidayTypes.SpecialNonWorking => $"{Base} bg-amber-50 text-amber-800 ring-amber-600/20",
        _ => $"{Base} bg-violet-50 text-violet-700 ring-violet-600/20",
    };

    /// <summary>Solid fill for calendar day cells.</summary>
    public static string DayFillForHolidayType(string type) => type switch
    {
        HolidayTypes.Regular => "bg-rose-500 text-white",
        HolidayTypes.SpecialNonWorking => "bg-amber-400 text-amber-950",
        _ => "bg-violet-500 text-white",
    };

    public static string ForRoleLabel(string? label) => label switch
    {
        RoleLabels.Admin => $"{Base} bg-gold-100 text-gold-800 ring-gold-600/30",
        RoleLabels.Hr => $"{Base} bg-brand-50 text-brand-700 ring-brand-600/20",
        RoleLabels.TeachingEmployee => $"{Base} bg-emerald-50 text-emerald-700 ring-emerald-600/20",
        _ => $"{Base} bg-sky-50 text-sky-700 ring-sky-600/20",
    };
}

/// <summary>
/// Model for Views/Shared/_XlsxPreviewPage.cshtml: a filled workbook drawn page by page, like a PDF viewer.
/// Every module that fills an official .xlsx shows its form through this one page.
/// </summary>
public sealed class XlsxPreviewViewModel
{
    /// <summary>Line one of the toolbar, e.g. "Application for Leave · JUAN S. DELA CRUZ".</summary>
    public required string Heading { get; init; }

    /// <summary>Line two, naming the form, e.g. "CS Form No. 6 (Revised 2020)".</summary>
    public required string Subtitle { get; init; }

    /// <summary>A key from Infrastructure/Icons.cs.</summary>
    public required string Icon { get; init; }

    public required string FileName { get; init; }
    public required string DownloadUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }
    public required XlsxPreviewResult Preview { get; init; }

    /// <summary>Shown when the workbook could be built but not drawn.</summary>
    public string FallbackNote { get; init; } = "The file is ready all the same. Use Download Excel to save it.";
}
