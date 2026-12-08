using System.ComponentModel.DataAnnotations;
using Erms.Models.Constants;

namespace Erms.Models.Entities;

/// <summary>Table: ServiceRecords. The active appointment has DateTo = NULL (shown as PRESENT).</summary>
public class ServiceRecord : IUserOwned, IHasTimestamps
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    public DateOnly DateFrom { get; set; }

    /// <summary>NULL = PRESENT.</summary>
    public DateOnly? DateTo { get; set; }

    /// <summary>
    /// The plantilla position this line appoints to, when it is one of ours. NULL for service in
    /// another agency or an item that no longer exists; <see cref="Designation"/> carries those.
    /// </summary>
    public int? PositionId { get; set; }
    public Position? Position { get; set; }

    /// <summary>
    /// The title as it printed on the appointment, snapshotted when the line was saved. A service
    /// record is a legal document, so renaming a position must not rewrite what someone held in 2019.
    /// </summary>
    [MaxLength(150)] public string Designation { get; set; } = string.Empty;

    /// <summary>e.g. PERMANENT, PROMOTED, REASSIGNED, SEPARATED.</summary>
    [MaxLength(50)] public string Status { get; set; } = string.Empty;

    /// <summary>The salary printed in the form's Salary column, as HR enters it.</summary>
    public decimal Salary { get; set; }

    [MaxLength(255)] public string? StationPlace { get; set; }
    [MaxLength(50)] public string? Branch { get; set; }
    [MaxLength(50)] public string? LeaveWithoutPay { get; set; }
    public DateOnly? SeparationDate { get; set; }
    [MaxLength(255)] public string? SeparationCause { get; set; }

    /// <summary>HR's own note on why the line exists (NBC number, step increment, transfer). Hidden column on the form.</summary>
    [MaxLength(255)] public string? Remarks { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Table: ServiceRecordTemplate (single row, Id = 1). The wording printed on every Service Record:
/// the letterhead, the two certifications and the signatory. HR edits it in the system, so a new region,
/// division, school or principal needs no new template file.
/// </summary>
public class ServiceRecordTemplate
{
    public int Id { get; set; }

    // Letterhead, line by line, exactly as it prints above the title.
    [MaxLength(150)] public string Line1 { get; set; } = "Republic of the Philippines";
    [MaxLength(150)] public string Line2 { get; set; } = "Department of Education";
    [MaxLength(150)] public string? Line3 { get; set; }
    [MaxLength(150)] public string? Line4 { get; set; }
    [MaxLength(150)] public string? Line5 { get; set; }

    [MaxLength(100)] public string Title { get; set; } = "SERVICE RECORD";

    /// <summary>The note beside the name, one line per row of the form (up to three).</summary>
    [MaxLength(500)] public string? NameNote { get; set; }

    /// <summary>"THIS IS TO CERTIFY that the employee named herein above ..."</summary>
    [MaxLength(1000)] public string? CertificationText { get; set; }

    /// <summary>"Issued in compliance with Executive Order No. 54 ..."</summary>
    [MaxLength(1000)] public string? IssuedText { get; set; }

    [MaxLength(100)] public string NothingFollows { get; set; } = "*** NOTHING FOLLOWS ***";
    [MaxLength(100)] public string CertifiedCorrect { get; set; } = "CERTIFIED CORRECT:";

    /// <summary>The two short lines printed left of the signature ("Not valid" / "w/out seal").</summary>
    [MaxLength(100)] public string? SealNote { get; set; }

    [MaxLength(150)] public string? SignatoryName { get; set; }
    [MaxLength(150)] public string? SignatoryPosition { get; set; }

    /// <summary>Printed at the foot of the page ("Prepared by: ..."); blank leaves the footer empty.</summary>
    [MaxLength(150)] public string? PreparedBy { get; set; }

    /// <summary>Print a repeated value as "-do-", the way the form is written by hand.</summary>
    public bool UseDitto { get; set; } = true;

    public int? UpdatedById { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table: LeaveApplications (CSC Form 6 and CTO Form 08).</summary>
public class LeaveApplication : IUserOwned, IHasTimestamps
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    [MaxLength(255)] public string? OfficeDepartment { get; set; }
    public DateOnly DateOfFiling { get; set; }
    [MaxLength(150)] public string? Position { get; set; }

    /// <summary>
    /// The monthly salary printed in the form's Salary column, snapshotted from the matrix when the
    /// application was filed. Frozen: a later step increment or a new tranche must not change what a
    /// signed form said. Falls back to the service record when no matrix covers the date.
    /// </summary>
    public decimal Salary { get; set; }

    /// <summary>The grade the snapshot came from, or NULL when it came from the service record.</summary>
    public int? SalaryGrade { get; set; }

    /// <summary>The step the snapshot came from, or NULL when it came from the service record.</summary>
    public int? SalaryStep { get; set; }

    /// <summary>
    /// The date the salary was read at: the first day of the leave, so the figure is what the
    /// employee was actually earning when the leave began.
    /// </summary>
    public DateOnly? SalaryAsOf { get; set; }

    /// <summary>
    /// True when a step increment falls inside the leave, so the salary changes mid-period. The form
    /// still carries the start-date figure; this only tells HR to look.
    /// </summary>
    public bool SalarySpansIncrement { get; set; }

    /// <summary>One of the 15 CSC leave types or CTO.</summary>
    [MaxLength(60)] public string LeaveType { get; set; } = string.Empty;
    [MaxLength(255)] public string? LeaveTypeOthers { get; set; }
    [MaxLength(100)] public string? LeaveDetails { get; set; }
    [MaxLength(255)] public string? LeaveDetailsSpecific { get; set; }

    /// <summary>First and last calendar day of the request (used for working-day and overlap checks).</summary>
    public DateOnly DateFrom { get; set; }
    public DateOnly DateTo { get; set; }

    /// <summary>Inclusive dates as printed on the form.</summary>
    [MaxLength(500)] public string? InclusiveDates { get; set; }

    public decimal WorkingDays { get; set; }

    /// <summary>"Requested" or "Not Requested".</summary>
    [MaxLength(20)] public string? Commutation { get; set; }

    public decimal ServiceCreditsUsed { get; set; }
    public decimal SeminarCreditsUsed { get; set; }
    public decimal ScDeduction { get; set; }
    public decimal CreditsDeducted { get; set; }
    public decimal DaysWithPay { get; set; }
    public decimal DaysWithoutPay { get; set; }
    [MaxLength(30)] public string? PayStatus { get; set; }

    public byte[]? Attachment { get; set; }

    /// <summary>PENDING, APPROVED or DISAPPROVED.</summary>
    [MaxLength(15)] public string Status { get; set; } = LeaveStatuses.Pending;
    [MaxLength(1000)] public string? HrRemarks { get; set; }

    public int? ReviewedById { get; set; }
    public DateTime? ReviewedAt { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table: LeaveCreditBalances (1:1 with Users).</summary>
public class LeaveCreditBalance : IUserOwned
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    public decimal VlBalance { get; set; }
    public decimal SlBalance { get; set; }
    public decimal ServiceCredits { get; set; }
    public decimal SeminarCredits { get; set; }

    /// <summary>Also used as an optimistic concurrency token for approvals.</summary>
    public DateTime LastUpdatedAt { get; set; }
}

/// <summary>Table: LeaveCreditLogs. Append-only ledger: updates and deletes are rejected in ErmsDbContext.</summary>
public class LeaveCreditLog : IUserOwned
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>MonthlyAccrual, Seminar, LeaveDeduction, ManualAdjustment.</summary>
    [MaxLength(30)] public string Source { get; set; } = string.Empty;

    /// <summary>VL, SL, ServiceCredit, SeminarCredit.</summary>
    [MaxLength(20)] public string LeaveBucket { get; set; } = string.Empty;

    /// <summary>Signed amount (+ credit, - debit).</summary>
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }

    [MaxLength(50)] public string? ReferenceType { get; set; }
    public int? ReferenceId { get; set; }
    [MaxLength(500)] public string? Remarks { get; set; }

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Table: LeaveCreditSettings (single row, Id = 1).</summary>
public class LeaveCreditSetting
{
    public int Id { get; set; }
    public decimal MonthlyVlAccrual { get; set; } = 1.25m;
    public decimal MonthlySlAccrual { get; set; } = 1.25m;

    /// <summary>Service credit days earned per seminar hour (CreditsEarned = Hours * Rate).</summary>
    public decimal SeminarHourRate { get; set; } = 0.125m;

    /// <summary>Last month accrued, "yyyy-MM".</summary>
    [MaxLength(7)] public string? LastAccrualPeriod { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table: Seminars. Seminar/training claims by teaching staff.</summary>
public class Seminar : IUserOwned, IHasTimestamps
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    [MaxLength(255)] public string Title { get; set; } = string.Empty;
    [MaxLength(255)] public string? Venue { get; set; }
    [MaxLength(255)] public string? Sponsor { get; set; }
    public DateOnly DateFrom { get; set; }
    public DateOnly DateTo { get; set; }
    public decimal Hours { get; set; }
    public decimal Rate { get; set; }
    public decimal CreditsEarned { get; set; }
    public byte[]? Attachment { get; set; }

    [MaxLength(15)] public string Status { get; set; } = ReviewStatuses.Pending;
    [MaxLength(1000)] public string? HrRemarks { get; set; }
    public int? ReviewedById { get; set; }
    public DateTime? ReviewedAt { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table: ServiceCredits. Credits granted to an employee (from a seminar or other approved work).</summary>
public class ServiceCredit : IUserOwned
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    public int? SeminarId { get; set; }
    public Seminar? Seminar { get; set; }

    [MaxLength(255)] public string Description { get; set; } = string.Empty;
    public DateOnly DateEarned { get; set; }
    public decimal Credits { get; set; }
    public DateOnly? ExpiresOn { get; set; }

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
}
/// <summary>Table: CtoApplications. One request to spend compensatory overtime credits (HRDS-PAD Form No. 08).</summary>
public class CtoApplication : IUserOwned, IHasTimestamps
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    [MaxLength(255)] public string? OfficeDepartment { get; set; }
    [MaxLength(150)] public string? Position { get; set; }
    public DateOnly DateOfFiling { get; set; }

    /// <summary>First and last calendar day off (used for the overlap check).</summary>
    public DateOnly DateFrom { get; set; }
    public DateOnly DateTo { get; set; }

    /// <summary>Inclusive dates as printed on the form.</summary>
    [MaxLength(500)] public string? InclusiveDates { get; set; }

    /// <summary>Hours spent. The form allows blocks of four or eight only.</summary>
    public decimal HoursUsed { get; set; }

    /// <summary>HoursUsed / 8, printed as "Number of Day (s) Applied for".</summary>
    public decimal DaysApplied { get; set; }

    [MaxLength(500)] public string? Purpose { get; set; }

    /// <summary>Balance the applicant had when the request was filed, for the form's COC certification.</summary>
    public decimal BalanceBefore { get; set; }
    public decimal BalanceAfter { get; set; }

    /// <summary>PENDING, APPROVED or DISAPPROVED.</summary>
    [MaxLength(15)] public string Status { get; set; } = LeaveStatuses.Pending;
    [MaxLength(1000)] public string? HrRemarks { get; set; }

    public int? ReviewedById { get; set; }
    public DateTime? ReviewedAt { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table: CtoCreditLedger. Append-only, like LeaveCreditLogs: updates and deletes are rejected.</summary>
public class CtoCreditLedger : IUserOwned
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>Earned, Used or ManualAdjustment.</summary>
    [MaxLength(30)] public string Source { get; set; } = string.Empty;

    /// <summary>The day the overtime was rendered (Earned) or the first day off (Used).</summary>
    public DateOnly OvertimeDate { get; set; }

    /// <summary>Signed hours (+ earned, - used).</summary>
    public decimal Hours { get; set; }
    public decimal BalanceAfter { get; set; }

    /// <summary>Why the overtime was rendered, or what the credits were spent on.</summary>
    [MaxLength(500)] public string? Remarks { get; set; }

    [MaxLength(50)] public string? ReferenceType { get; set; }
    public int? ReferenceId { get; set; }

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class OfficialFormTemplate
{
    public int Id { get; set; }

    /// <summary>LEAVE for CS Form No. 6, CTO for HRDS-PAD Form No. 08.</summary>
    [MaxLength(10)] public string FormKey { get; set; } = string.Empty;

    /// <summary>Printed in the office/department box when the employee's service record names no station.</summary>
    [MaxLength(255)] public string? OfficeDepartment { get; set; }

    /// <summary>Certifies the credits: the Administrative Officer on CS Form No. 6's 7.A and the CTO's COC block.</summary>
    [MaxLength(150)] public string? CertifierName { get; set; }
    [MaxLength(150)] public string? CertifierPosition { get; set; }

    /// <summary>Recommends approval: the School Principal.</summary>
    [MaxLength(150)] public string? RecommenderName { get; set; }
    [MaxLength(150)] public string? RecommenderPosition { get; set; }

    /// <summary>Approves a request of five days or less.</summary>
    [MaxLength(150)] public string? ApproverShortName { get; set; }

    /// <summary>The approver's title, one line per row of the signature block.</summary>
    [MaxLength(500)] public string? ApproverShortPosition { get; set; }

    /// <summary>Approves a request beyond five days.</summary>
    [MaxLength(150)] public string? ApproverLongName { get; set; }
    [MaxLength(500)] public string? ApproverLongPosition { get; set; }

    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}