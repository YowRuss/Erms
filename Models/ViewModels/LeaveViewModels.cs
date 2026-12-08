using Erms.Models.Constants;
using Erms.Services.Common;

namespace Erms.Models.ViewModels;

/// <summary>
/// The name block CS Form No. 6 prints: last, first and middle name in that order, then position and office.
/// Every part comes from the employee's account, position and service record - none of it is retyped.
/// </summary>
public sealed record LeaveSubject(
    string Surname,
    string GivenName,
    string? MiddleName,
    string? Suffix,
    string? Position,
    string? OfficeDepartment,
    decimal Salary,
    /// <summary>The grade and step the salary was read from, or null when it came from the service record.</summary>
    int? SalaryGrade = null,
    int? SalaryStep = null,

    /// <summary>The schedule it was read from, for the line under the Salary box.</summary>
    string? SalaryMatrix = null)
{
    /// <summary>"DELA CRUZ, JUAN S." - the order box 2 of the form prints.</summary>
    public string FormalName
    {
        get
        {
            var middle = string.IsNullOrWhiteSpace(MiddleName) ? "" : $" {MiddleName!.Trim()[0]}.";
            var suffix = string.IsNullOrWhiteSpace(Suffix) ? "" : $" {Suffix.Trim()}";
            return $"{Surname}, {GivenName}{middle}{suffix}";
        }
    }

    public string FullName
    {
        get
        {
            var middle = string.IsNullOrWhiteSpace(MiddleName) ? "" : $" {MiddleName!.Trim()[0]}.";
            var suffix = string.IsNullOrWhiteSpace(Suffix) ? "" : $" {Suffix.Trim()}";
            return $"{GivenName}{middle} {Surname}{suffix}";
        }
    }
}

/// <summary>What the employee fills in. Strings, so a bad value is shown back as typed with its error.</summary>
public sealed class LeaveForm
{
    public int? Id { get; set; }

    // 6.A
    public string? LeaveType { get; set; }
    public string? LeaveTypeOthers { get; set; }

    // 6.B
    public string? LeaveDetails { get; set; }
    public string? LeaveDetailsSpecific { get; set; }

    // 6.C
    public string? DateFrom { get; set; }
    public string? DateTo { get; set; }
    public string? WorkingDays { get; set; }

    // 6.D
    public string? Commutation { get; set; } = Commutations.NotRequested;

    /// <summary>Printed on the form; left blank it is built from the dates.</summary>
    public string? InclusiveDates { get; set; }
}

/// <summary>Leave credits as of today, shown beside the form and checked on approval.</summary>
public sealed record LeaveBalance(decimal Vacation, decimal Sick, decimal ServiceCredits, decimal SeminarCredits)
{
    public decimal For(string? bucket) => bucket switch
    {
        LeaveBuckets.Vacation => Vacation,
        LeaveBuckets.Sick => Sick,
        _ => 0m,
    };

    public static readonly LeaveBalance Empty = new(0m, 0m, 0m, 0m);
}

/// <summary>
/// What Views/Shared/Leave/_LeaveForm.cshtml needs: the same boxes serve the employee filling them in
/// and HR reading them back, so the only difference is ReadOnly.
/// </summary>
public sealed record LeaveFormContext(LeaveForm Form, LeaveSubject Subject, DateOnly DateOfFiling, bool ReadOnly);

/// <summary>The apply page: the form, who it is for, and what they have to spend.</summary>
public sealed class LeaveApplyViewModel
{
    public required LeaveForm Form { get; init; }
    public required LeaveSubject Subject { get; init; }
    public required LeaveBalance Balance { get; init; }
    public required DateOnly Today { get; init; }

    /// <summary>What the printed form still needs before it reads as a finished document.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    public required string SaveUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }

    /// <summary>True after a failed save, so the posted values are shown instead of a fresh form.</summary>
    public bool HasPostedValues { get; init; }
}

/// <summary>One row of a Leave list.</summary>
public sealed record LeaveListItem(
    int Id,
    int UserId,
    string EmployeeName,
    string LeaveType,
    string? LeaveTypeOthers,
    DateOnly DateFrom,
    DateOnly DateTo,
    decimal WorkingDays,
    string Status,
    DateOnly DateOfFiling,
    DateTime? ReviewedAt,
    string? ReviewedBy)
{
    public string TypeLabel => LeaveType == LeaveTypes.Others && !string.IsNullOrWhiteSpace(LeaveTypeOthers)
        ? LeaveTypeOthers!
        : LeaveType;
}

/// <summary>Filters carried in the query string of every Leave list.</summary>
public sealed class LeaveQuery
{
    public string? Search { get; set; }
    public string? Status { get; set; }
    public string? LeaveType { get; set; }
    public int Page { get; set; } = 1;

    public bool HasFilter =>
        !string.IsNullOrWhiteSpace(Search) || !string.IsNullOrWhiteSpace(Status) || !string.IsNullOrWhiteSpace(LeaveType);
}

/// <summary>My Requests, Pending Approvals and Records all render through this.</summary>
public sealed class LeaveIndexViewModel
{
    public required PagedResult<LeaveListItem> Results { get; init; }
    public required LeaveQuery Query { get; init; }

    /// <summary>Page title and the sentence under it.</summary>
    public required string Heading { get; init; }
    public required string Intro { get; init; }

    /// <summary>True on Pending Approvals and Records: rows carry the employee and a Review action.</summary>
    public bool ShowEmployee { get; init; }
    public bool CanReview { get; init; }

    /// <summary>Null on the HR lists, where there is nothing for HR to apply for.</summary>
    public string? ApplyUrl { get; init; }

    public LeaveBalance? Balance { get; init; }
    public required Func<int, string> PageUrl { get; init; }
    public required Func<int, string> PreviewUrl { get; init; }
    public Func<int, string>? ReviewUrl { get; init; }
}

/// <summary>The HR review page: the whole application, the applicant's credits, and the decision.</summary>
public sealed class LeaveReviewViewModel
{
    public required int Id { get; init; }
    public required LeaveSubject Subject { get; init; }
    public required LeaveForm Form { get; init; }
    public required LeaveBalance Balance { get; init; }
    public required string Status { get; init; }
    public required DateOnly DateOfFiling { get; init; }

    /// <summary>Credits this application would take, worked out when it was filed.</summary>
    public decimal DaysWithPay { get; init; }
    /// <summary>The salary frozen onto this application, and where it came from.</summary>
    public decimal Salary { get; init; }
    public int? SalaryGrade { get; init; }
    public int? SalaryStep { get; init; }
    public DateOnly? SalaryAsOf { get; init; }

    /// <summary>A step increment falls inside the leave, so HR may want to look before approving.</summary>
    public bool SalarySpansIncrement { get; init; }
    public decimal DaysWithoutPay { get; init; }

    public string? HrRemarks { get; init; }
    public string? ReviewedBy { get; init; }
    public DateTime? ReviewedAt { get; init; }

    public required string DecisionUrl { get; init; }
    public required string PreviewUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }

    public bool CanDecide => Status == LeaveStatuses.Pending;
}

/// <summary>Posted by the review page. Only these three fields are bound.</summary>
public sealed class LeaveDecisionForm
{
    public string? Decision { get; set; }
    public string? HrRemarks { get; set; }
    public string? DaysWithoutPay { get; set; }
}