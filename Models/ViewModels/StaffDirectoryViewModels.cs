using Erms.Services.Accounts;
using Erms.Services.Common;
using Erms.Services.Staff;

namespace Erms.Models.ViewModels;

/// <summary>Query string of /HR/Employees: ?search=&amp;filter=&amp;sex=&amp;positionId=&amp;page=</summary>
public sealed class StaffDirectoryQuery
{
    /// <summary>Name, username / ID number, Agency Employee No. or e-mail.</summary>
    public string? Search { get; set; }

    /// <summary>all, teaching, non-teaching, unassigned, incomplete-pds, inactive.</summary>
    public string? Filter { get; set; }

    /// <summary>male, female (from PDS Section I).</summary>
    public string? Sex { get; set; }

    public int? PositionId { get; set; }

    public int Page { get; set; } = 1;

    public bool HasFacets => !string.IsNullOrWhiteSpace(Search) || !string.IsNullOrWhiteSpace(Sex) || PositionId is not null;
}

public sealed class StaffDirectoryViewModel
{
    public required StaffDirectoryQuery Query { get; init; }

    /// <summary>Current page of employees for the table.</summary>
    public required PagedResult<StaffDirectoryItem> Employees { get; init; }

    public required string ActiveFilter { get; init; }

    // Live counts for the filter buttons (they respect search, sex and position).
    public int AllCount { get; init; }
    public int TeachingCount { get; init; }
    public int NonTeachingCount { get; init; }
    public int UnassignedCount { get; init; }
    public int IncompletePdsCount { get; init; }
    public int InactiveCount { get; init; }

    /// <summary>Plantilla positions for the position dropdown.</summary>
    public required IReadOnlyList<PositionOption> Positions { get; init; }
}

public sealed class StaffProfileViewModel
{
    public required StaffProfile Profile { get; init; }

    /// <summary>What the employee earns today, from the salary schedule. Null when it cannot be worked out.</summary>
    public Erms.Services.Salary.SalarySnapshot? Salary { get; init; }

    /// <summary>Their step history, so HR can record the next one without leaving this page.</summary>
    public Erms.Services.Salary.StepHistoryView? Steps { get; init; }

    /// <summary>The form the step panel posts; carries whatever was rejected so it is shown back.</summary>
    public Erms.Services.Salary.StepGrantForm StepForm { get; init; } = new();
}

public sealed class StaffPdsViewModel
{
    public required StaffIdentity Employee { get; init; }

    /// <summary>The employee's PDS, read-only (only the employee edits it).</summary>
    public required PdsWorkspaceViewModel Workspace { get; init; }
}

public sealed class StaffSalnViewModel
{
    public required StaffIdentity Employee { get; init; }
    public required IReadOnlyList<SalnFilingRow> Filings { get; init; }
}

public sealed class StaffServiceRecordViewModel
{
    public required StaffIdentity Employee { get; init; }
    public required IReadOnlyList<ServiceRecordRow> Records { get; init; }
}

/// <summary>Deterministic avatar colours so the same employee always gets the same initials badge.</summary>
public static class Avatars
{
    private static readonly string[] Palettes =
    [
        "bg-brand-100 text-brand-800",
        "bg-emerald-100 text-emerald-800",
        "bg-amber-100 text-amber-800",
        "bg-sky-100 text-sky-800",
        "bg-rose-100 text-rose-800",
        "bg-violet-100 text-violet-800",
        "bg-teal-100 text-teal-800",
    ];

    public static string ColorFor(int id) => Palettes[Math.Abs(id) % Palettes.Length];
}

/// <summary>Model for Views/Employees/_EmployeeHeader.cshtml.</summary>
public sealed record EmployeeHeaderModel(StaffIdentity Employee, string ActiveTab);