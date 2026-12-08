using Erms.Models.Constants;
using Erms.Services.Common;

namespace Erms.Models.ViewModels;

/// <summary>What the employee fills in on HRDS-PAD Form No. 08. Strings, so a bad value is shown back as typed.</summary>
public sealed class CtoForm
{
    public int? Id { get; set; }
    public string? DateFrom { get; set; }
    public string? DateTo { get; set; }

    /// <summary>Hours spent. The form allows blocks of four or eight only.</summary>
    public string? HoursUsed { get; set; }

    public string? Purpose { get; set; }

    /// <summary>Printed on the form; left blank it is built from the dates.</summary>
    public string? InclusiveDates { get; set; }
}

/// <summary>Compensatory overtime credits: earned, spent, and what is left.</summary>
public sealed record CtoBalance(decimal Earned, decimal Used, decimal Pending)
{
    /// <summary>Earned less what is already spent. Pending requests are held back separately.</summary>
    public decimal Remaining => Earned - Used;

    /// <summary>What a new request may draw on: the balance less whatever is still awaiting a decision.</summary>
    public decimal Available => Remaining - Pending;

    public decimal Days => Remaining / CtoRules.HoursPerDay;

    public static readonly CtoBalance Empty = new(0m, 0m, 0m);
}

/// <summary>One line of the COC ledger, as the form's table prints it.</summary>
public sealed record CtoLedgerItem(
    long Id,
    string Source,
    DateOnly OvertimeDate,
    decimal Hours,
    decimal BalanceAfter,
    string? Remarks,
    string? RecordedBy,
    DateTime CreatedAt);

/// <summary>What Views/Shared/Cto/_CtoForm.cshtml needs; ReadOnly is the only difference between
/// the employee filling it in and HR reading it back.</summary>
public sealed record CtoFormContext(CtoForm Form, LeaveSubject Subject, DateOnly DateOfFiling, bool ReadOnly);

/// <summary>The apply page: the form, who it is for, and the credits they have to spend.</summary>
public sealed class CtoApplyViewModel
{
    public required CtoForm Form { get; init; }
    public required LeaveSubject Subject { get; init; }
    public required CtoBalance Balance { get; init; }
    public required DateOnly Today { get; init; }

    public IReadOnlyList<string> Missing { get; init; } = [];

    public required string SaveUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }
    public bool HasPostedValues { get; init; }
}

/// <summary>One row of a CTO list.</summary>
public sealed record CtoListItem(
    int Id,
    int UserId,
    string EmployeeName,
    DateOnly DateFrom,
    DateOnly DateTo,
    decimal HoursUsed,
    decimal DaysApplied,
    string? Purpose,
    string Status,
    DateOnly DateOfFiling,
    DateTime? ReviewedAt,
    string? ReviewedBy);

public sealed class CtoQuery
{
    public string? Search { get; set; }
    public string? Status { get; set; }
    public int Page { get; set; } = 1;

    public bool HasFilter => !string.IsNullOrWhiteSpace(Search) || !string.IsNullOrWhiteSpace(Status);
}

/// <summary>My Requests, Pending Approvals and Records all render through this.</summary>
public sealed class CtoIndexViewModel
{
    public required PagedResult<CtoListItem> Results { get; init; }
    public required CtoQuery Query { get; init; }
    public required string Heading { get; init; }
    public required string Intro { get; init; }

    public bool ShowEmployee { get; init; }
    public bool CanReview { get; init; }
    public string? ApplyUrl { get; init; }
    public CtoBalance? Balance { get; init; }

    public required Func<int, string> PageUrl { get; init; }
    public required Func<int, string> PreviewUrl { get; init; }
    public Func<int, string>? ReviewUrl { get; init; }
}

/// <summary>The HR review page for one CTO request.</summary>
public sealed class CtoReviewViewModel
{
    public required int Id { get; init; }
    public required LeaveSubject Subject { get; init; }
    public required CtoForm Form { get; init; }
    public required CtoBalance Balance { get; init; }
    public required string Status { get; init; }
    public required DateOnly DateOfFiling { get; init; }
    /// <summary>The hours as a number. Form.HoursUsed is the string the employee typed, for echoing back;
    /// the 7.A table does arithmetic, so it needs this rather than parsing a formatted string in the view.</summary>
    public decimal HoursUsed { get; init; }
    public decimal BalanceBefore { get; init; }
    public decimal BalanceAfter { get; init; }

    public string? HrRemarks { get; init; }
    public string? ReviewedBy { get; init; }
    public DateTime? ReviewedAt { get; init; }

    public required string DecisionUrl { get; init; }
    public required string PreviewUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }

    public bool CanDecide => Status == LeaveStatuses.Pending;
}

/// <summary>Posted by the CTO review page. Only these two fields are bound.</summary>
public sealed class CtoDecisionForm
{
    public string? Decision { get; set; }
    public string? HrRemarks { get; set; }
}

/// <summary>HR records overtime rendered, which is what creates the credits.</summary>
public sealed class CtoCreditForm
{
    public int? UserId { get; set; }
    public string? OvertimeDate { get; set; }
    public string? Hours { get; set; }
    public string? Remarks { get; set; }
}

/// <summary>The COC ledger page: one employee's earned and spent credits.</summary>
public sealed class CtoCreditsViewModel
{
    public required int UserId { get; init; }
    public required LeaveSubject Subject { get; init; }
    public required CtoBalance Balance { get; init; }
    public required IReadOnlyList<CtoLedgerItem> Ledger { get; init; }
    public required CtoCreditForm Form { get; init; }

    /// <summary>Null for an employee looking at their own credits: only HR may add them.</summary>
    public string? AddUrl { get; init; }

    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }
}