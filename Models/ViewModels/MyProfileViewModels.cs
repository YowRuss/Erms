using Erms.Models.Entities;
using Erms.Services.Staff;

namespace Erms.Models.ViewModels;

/// <summary>
/// The contact block of the profile page: items 19-21 of the PDS plus the residential address.
/// Strings throughout, so a rejected value is shown back exactly as the employee typed it.
/// </summary>
public sealed class ProfileContactForm
{
    public string? TelephoneNo { get; set; }
    public string? MobileNo { get; set; }
    public string? EmailAddress { get; set; }

    public string? ResRegion { get; set; }
    public string? ResHouseNo { get; set; }
    public string? ResStreet { get; set; }
    public string? ResSubdivision { get; set; }
    public string? ResBarangay { get; set; }
    public string? ResCity { get; set; }
    public string? ResProvince { get; set; }
    public string? ResZipcode { get; set; }

    public static ProfileContactForm From(PdsPersonalInfo? p) => p is null ? new ProfileContactForm() : new()
    {
        TelephoneNo = p.TelephoneNo,
        MobileNo = p.MobileNo,
        EmailAddress = p.EmailAddress,
        ResRegion = p.ResRegion,
        ResHouseNo = p.ResHouseNo,
        ResStreet = p.ResStreet,
        ResSubdivision = p.ResSubdivision,
        ResBarangay = p.ResBarangay,
        ResCity = p.ResCity,
        ResProvince = p.ResProvince,
        ResZipcode = p.ResZipcode,
    };
}

/// <summary>
/// What a user may change about their own account: the address a password reset goes to, and an
/// emergency contact. Both live on the user record, not the PDS.
/// </summary>
public sealed class OwnAccountForm
{
    public string? RecoveryEmail { get; set; }
    public string? EmergencyContactPerson { get; set; }
    public string? EmergencyContactNumber { get; set; }

    public static OwnAccountForm From(Erms.Services.Staff.StaffProfile p) => new()
    {
        RecoveryEmail = p.RecoveryEmail,
        EmergencyContactPerson = p.EmergencyContactPerson,
        EmergencyContactNumber = p.EmergencyContactNumber,
    };
}

/// <summary>
/// The signed-in employee's own profile. Reuses the same <see cref="StaffProfile"/> HR sees under
/// Staff Profiling, so the two pages can never disagree about an employee's own details.
/// </summary>
public sealed class MyProfileViewModel
{
    public required StaffProfile Profile { get; init; }
    public required ProfileContactForm Contact { get; init; }
    public required LeaveBalance Leave { get; init; }
    public required CtoBalance Cto { get; init; }

    /// <summary>False until the PDS personal tab has been saved once; there is no row to write to yet.</summary>
    public required bool CanEditContact { get; init; }

    /// <summary>What they earn today and the step it came from. Null when it cannot be worked out.</summary>
    public Erms.Services.Salary.SalarySnapshot? Salary { get; init; }

    /// <summary>When their next step falls due. HR records it; the employee only sees it.</summary>
    public DateOnly? NextStepDueOn { get; init; }
    public bool AtMaxStep { get; init; }

    public required OwnAccountForm Account { get; init; }

    /// <summary>
    /// False for HR and Admin. The /My/* record routes are Employee-only, so their cards and links
    /// are left off rather than shown and then refused.
    /// </summary>
    public required bool IsEmployee { get; init; }
}