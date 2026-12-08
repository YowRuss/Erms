namespace Erms.Models.Constants;

/// <summary>Users.RoleId values. Role 4 from the legacy system is merged into HR/Admin.</summary>
public static class RoleIds
{
    public const int Employee = 1;
    public const int Hr = 2;
    public const int Admin = 3;

    public static bool IsValid(int roleId) => roleId is Employee or Hr or Admin;
}

/// <summary>Role names carried in the auth cookie (ClaimTypes.Role).</summary>
public static class RoleNames
{
    public const string Employee = "Employee";
    public const string Hr = "HR";
    public const string Admin = "Admin";

    public static string FromRoleId(int roleId) => roleId switch
    {
        RoleIds.Hr => Hr,
        RoleIds.Admin => Admin,
        _ => Employee,
    };
}

/// <summary>Display labels: EMP-T, EMP-NT, HR, ADMIN.</summary>
public static class RoleLabels
{
    public const string TeachingEmployee = "EMP-T";
    public const string NonTeachingEmployee = "EMP-NT";
    public const string Hr = "HR";
    public const string Admin = "ADMIN";

    public static string For(int roleId, int employeeType) => roleId switch
    {
        RoleIds.Hr => Hr,
        RoleIds.Admin => Admin,
        _ => employeeType == EmployeeTypes.Teaching ? TeachingEmployee : NonTeachingEmployee,
    };
}

/// <summary>Users.EmployeeType values.</summary>
public static class EmployeeTypes
{
    public const int NonTeaching = 0;
    public const int Teaching = 1;

    public static int FromCategory(string category) =>
        category == PositionCategories.Teaching ? Teaching : NonTeaching;
}

public static class UserStatuses
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";
}

public static class PositionCategories
{
    public const string Teaching = "Teaching";
    public const string NonTeaching = "Non-Teaching";

    public static readonly IReadOnlyList<string> All = [Teaching, NonTeaching];

    public static bool IsValid(string? value) => value is Teaching or NonTeaching;
}

/// <summary>PdsPersonalInfo.Sex values.</summary>
public static class Sexes
{
    public const int Female = 0;
    public const int Male = 1;
}

public static class PdsStatuses
{
    public const string Draft = "Draft";
    public const string Complete = "Complete";
}
public static class SalnStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
}

/// <summary>"Compliance for" on the 2025 SALN form.</summary>
public static class SalnCompliance
{
    public const string Assumption = "Assumption";
    public const string Annual = "Annual";
    public const string Exit = "Exit";

    public static bool IsValid(string? value) => value is Assumption or Annual or Exit;

    public static string Label(string? value) => value switch
    {
        Assumption => "Assumption of office",
        Exit => "Exit",
        _ => "Annual filing",
    };
}

/// <summary>Spouses who are both in government may file jointly or separately.</summary>
public static class SalnFilingTypes
{
    public const string Joint = "Joint Filing";
    public const string Separate = "Separate Filing";
    public const string NotApplicable = "Not Applicable";

    public static readonly IReadOnlyList<string> All = [Joint, Separate, NotApplicable];

    public static bool IsValid(string? value) => value is Joint or Separate or NotApplicable;
}

public static class HolidayTypes
{
    public const string Regular = "Regular Holiday";
    public const string SpecialNonWorking = "Special Non-Working";
    public const string SchoolSuspension = "School Suspension";

    public static readonly IReadOnlyList<string> All = [Regular, SpecialNonWorking, SchoolSuspension];

    public static bool IsValid(string? value) => value is Regular or SpecialNonWorking or SchoolSuspension;
}

public static class LeaveStatuses
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Disapproved = "DISAPPROVED";
}

/// <summary>The 13 leave types CS Form No. 6 prints a check box for, plus the write-in line.</summary>
public static class LeaveTypes
{
    public const string Vacation = "Vacation Leave";
    public const string MandatoryForced = "Mandatory/Forced Leave";
    public const string Sick = "Sick Leave";
    public const string Maternity = "Maternity Leave";
    public const string Paternity = "Paternity Leave";
    public const string SpecialPrivilege = "Special Privilege Leave";
    public const string SoloParent = "Solo Parent Leave";
    public const string Study = "Study Leave";
    public const string Vawc = "10-Day VAWC Leave";
    public const string Rehabilitation = "Rehabilitation Privilege";
    public const string WomenSpecial = "Special Leave Benefits for Women";
    public const string Calamity = "Special Emergency (Calamity) Leave";
    public const string Adoption = "Adoption Leave";
    public const string Others = "Others";

    /// <summary>In the order the form prints them; the row is the label's row on the Form 6 sheet.</summary>
    public static readonly (string Type, int Row, string Citation)[] Printed =
    [
        (Vacation, 11, "Sec. 51, Rule XVI, Omnibus Rules Implementing E.O. No. 292"),
        (MandatoryForced, 13, "Sec. 25, Rule XVI, Omnibus Rules Implementing E.O. No. 292"),
        (Sick, 15, "Sec. 43, Rule XVI, Omnibus Rules Implementing E.O. No. 292"),
        (Maternity, 17, "R.A. No. 11210 / IRR issued by CSC, DOLE and SSS"),
        (Paternity, 19, "R.A. No. 8187 / CSC MC No. 71, s. 1998, as amended"),
        (SpecialPrivilege, 21, "Sec. 21, Rule XVI, Omnibus Rules Implementing E.O. No. 292"),
        (SoloParent, 23, "RA No. 8972 / CSC MC No. 8, s. 2004"),
        (Study, 25, "Sec. 68, Rule XVI, Omnibus Rules Implementing E.O. No. 292"),
        (Vawc, 27, "RA No. 9262 / CSC MC No. 15, s. 2005"),
        (Rehabilitation, 29, "Sec. 55, Rule XVI, Omnibus Rules Implementing E.O. No. 292"),
        (WomenSpecial, 31, "RA No. 9710 / CSC MC No. 25, s. 2010"),
        (Calamity, 33, "CSC MC No. 2, s. 2012, as amended"),
        (Adoption, 35, "R.A. No. 8552"),
    ];

    public static readonly string[] All = [.. Printed.Select(p => p.Type), Others];

    public static bool IsValid(string? type) => type is not null && All.Contains(type);

    /// <summary>Vacation and Special Privilege draw on the VL balance; Sick draws on SL. The rest are statutory.</summary>
    public static string? Bucket(string type) => type switch
    {
        Vacation or MandatoryForced or SpecialPrivilege => LeaveBuckets.Vacation,
        Sick => LeaveBuckets.Sick,
        _ => null,
    };
}

/// <summary>6.B of CS Form No. 6. Each option is a check box; the row is its label's row.</summary>
public static class LeaveDetails
{
    public const string WithinPhilippines = "Within the Philippines";
    public const string Abroad = "Abroad";
    public const string InHospital = "In Hospital";
    public const string OutPatient = "Out Patient";
    public const string MastersDegree = "Completion of Master's Degree";
    public const string BoardReview = "BAR/Board Examination Review";
    public const string Monetization = "Monetization of Leave Credits";
    public const string TerminalLeave = "Terminal Leave";

    /// <summary>Option, its check-box row, the row whose blank line takes the free text, and the leave types it belongs to.</summary>
    public static readonly (string Detail, int Row, string? TextCell, string[] ForTypes)[] Printed =
    [
        (WithinPhilippines, 13, "I13", [LeaveTypes.Vacation, LeaveTypes.SpecialPrivilege]),
        (Abroad, 15, "I15", [LeaveTypes.Vacation, LeaveTypes.SpecialPrivilege]),
        (InHospital, 19, "I19", [LeaveTypes.Sick]),
        (OutPatient, 21, "I21", [LeaveTypes.Sick]),
        (MastersDegree, 33, null, [LeaveTypes.Study]),
        (BoardReview, 35, null, [LeaveTypes.Study]),
        (Monetization, 39, null, []),
        (TerminalLeave, 41, null, []),
    ];

    public static readonly string[] All = [.. Printed.Select(p => p.Detail)];

    public static bool IsValid(string? detail) => detail is not null && All.Contains(detail);

    /// <summary>Options offered for a leave type: its own, plus the two that any type may use.</summary>
    public static IEnumerable<(string Detail, int Row, string? TextCell, string[] ForTypes)> For(string? type) =>
        Printed.Where(p => p.ForTypes.Length == 0 || (type is not null && p.ForTypes.Contains(type)));
}

public static class Commutations
{
    public const string NotRequested = "Not Requested";
    public const string Requested = "Requested";

    public static readonly string[] All = [NotRequested, Requested];

    public static bool IsValid(string? value) => value is not null && All.Contains(value);
}

/// <summary>CtoCreditLedger.Source values.</summary>
public static class CtoSources
{
    /// <summary>Overtime rendered and certified: hours in.</summary>
    public const string Earned = "Earned";

    /// <summary>An approved CTO application: hours out.</summary>
    public const string Used = "Used";

    public const string ManualAdjustment = "ManualAdjustment";
}

/// <summary>The CTO rules printed on the form itself.</summary>
public static class CtoRules
{
    /// <summary>"The CTO may be availed of in blocks of four (4) or eight (8) hours."</summary>
    public const decimal BlockHours = 4m;

    /// <summary>A working day is eight hours, so days applied for = hours / 8.</summary>
    public const decimal HoursPerDay = 8m;

    /// <summary>"...up to a maximum of five (5) consecutive days per single availment."</summary>
    public const int MaxConsecutiveDays = 5;

    /// <summary>COCs are forfeited if not used within one year of being earned.</summary>
    public const int ValidMonths = 12;
}
/// <summary>LeaveCreditLogs.Source values.</summary>
public static class LeaveCreditSources
{
    public const string MonthlyAccrual = "MonthlyAccrual";
    public const string Seminar = "Seminar";
    public const string LeaveDeduction = "LeaveDeduction";
    public const string ManualAdjustment = "ManualAdjustment";
}

/// <summary>LeaveCreditLogs.LeaveBucket values.</summary>
public static class LeaveBuckets
{
    public const string Vacation = "VL";
    public const string Sick = "SL";
    public const string ServiceCredit = "ServiceCredit";
    public const string SeminarCredit = "SeminarCredit";
}

public static class ReviewStatuses
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Disapproved = "DISAPPROVED";
}
