using System.ComponentModel.DataAnnotations;
using Erms.Models.Constants;

namespace Erms.Models.Entities;

// Personal Data Sheet (CS Form 212). Every table is keyed by UserId and cascades from Users.

/// <summary>Table: PdsPersonalInfo (1:1 with Users). Section I.</summary>
public class PdsPersonalInfo : IUserOwned
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    [MaxLength(100)] public string FirstName { get; set; } = string.Empty;
    [MaxLength(100)] public string? MiddleName { get; set; }
    [MaxLength(100)] public string LastName { get; set; } = string.Empty;
    [MaxLength(20)] public string? NameExtension { get; set; }

    public DateOnly DateOfBirth { get; set; } = new(2000, 1, 1);
    [MaxLength(255)] public string? PlaceOfBirth { get; set; }

    /// <summary>Sex at birth: 1 = Male, 0 = Female.</summary>
    public int Sex { get; set; } = Sexes.Female;

    /// <summary>Single, Married, Widowed, Separated or Others (CS Form 212 Revised 2026 item 6).</summary>
    [MaxLength(30)] public string? CivilStatus { get; set; }

    /// <summary>The "Other/s:" text when <see cref="CivilStatus"/> is Others.</summary>
    [MaxLength(50)] public string? CivilStatusOther { get; set; }

    /// <summary>Metres.</summary>
    public decimal? Height { get; set; }

    /// <summary>Kilograms.</summary>
    public decimal? Weight { get; set; }

    [MaxLength(5)] public string? BloodType { get; set; }

    /// <summary>1 = Filipino, 2 = Dual citizenship.</summary>
    public int Citizenship { get; set; } = 1;

    /// <summary>"By Birth" or "By Naturalization" (dual citizens).</summary>
    [MaxLength(30)] public string? CitizenshipType { get; set; }

    public int? CountryId { get; set; }
    public Country? Country { get; set; }

    // Items 10–15 of the Revised 2026 form: UMID, PAG-IBIG, PhilHealth, PhilSys (PCN), TIN, Agency Employee No.
    [MaxLength(30)] public string? UmidNo { get; set; }
    [MaxLength(30)] public string? PagibigNo { get; set; }
    [MaxLength(30)] public string? PhilhealthNo { get; set; }
    [MaxLength(30)] public string? PhilsysCardNo { get; set; }
    [MaxLength(30)] public string? TinNo { get; set; }
    [MaxLength(30)] public string? AgencyEmployeeNo { get; set; }

    // From the 2017 form (no longer printed on the Revised 2026 form); kept so existing data is not dropped.
    [MaxLength(30)] public string? GsisNo { get; set; }
    [MaxLength(30)] public string? SssNo { get; set; }

    [MaxLength(100)] public string? ResHouseNo { get; set; }
    [MaxLength(150)] public string? ResStreet { get; set; }
    [MaxLength(150)] public string? ResSubdivision { get; set; }
    [MaxLength(150)] public string? ResRegion { get; set; }
    [MaxLength(150)] public string? ResProvince { get; set; }
    [MaxLength(150)] public string? ResCity { get; set; }
    [MaxLength(150)] public string? ResBarangay { get; set; }
    [MaxLength(10)] public string? ResZipcode { get; set; }

    [MaxLength(100)] public string? PermHouseNo { get; set; }
    [MaxLength(150)] public string? PermStreet { get; set; }
    [MaxLength(150)] public string? PermSubdivision { get; set; }
    [MaxLength(150)] public string? PermRegion { get; set; }
    [MaxLength(150)] public string? PermProvince { get; set; }
    [MaxLength(150)] public string? PermCity { get; set; }
    [MaxLength(150)] public string? PermBarangay { get; set; }
    [MaxLength(10)] public string? PermZipcode { get; set; }

    /// <summary>"Contact no. and/or e-mail" on the Revised 2026 form.</summary>
    [MaxLength(100)] public string? TelephoneNo { get; set; }
    [MaxLength(30)] public string? MobileNo { get; set; }
    [MaxLength(150)] public string? EmailAddress { get; set; }

    /// <summary>"Draft" or "Complete".</summary>
    [MaxLength(10)] public string Status { get; set; } = PdsStatuses.Draft;
}

/// <summary>Table: PdsSpouses (one per user). Section II.</summary>
public class PdsSpouse : UserOwnedEntity
{
    [MaxLength(100)] public string? Surname { get; set; }
    [MaxLength(100)] public string? FirstName { get; set; }
    [MaxLength(100)] public string? MiddleName { get; set; }
    [MaxLength(20)] public string? NameExtension { get; set; }
    [MaxLength(150)] public string? Occupation { get; set; }
    [MaxLength(255)] public string? EmployerBusinessName { get; set; }
    [MaxLength(255)] public string? BusinessAddress { get; set; }
    [MaxLength(30)] public string? TelephoneNo { get; set; }
}

/// <summary>Table: PdsFathers (one per user).</summary>
public class PdsFather : UserOwnedEntity
{
    [MaxLength(100)] public string? Surname { get; set; }
    [MaxLength(100)] public string? FirstName { get; set; }
    [MaxLength(100)] public string? MiddleName { get; set; }
    [MaxLength(20)] public string? NameExtension { get; set; }
}

/// <summary>Table: PdsMothers (one per user). Mother's maiden name.</summary>
public class PdsMother : UserOwnedEntity
{
    [MaxLength(100)] public string? Surname { get; set; }
    [MaxLength(100)] public string? FirstName { get; set; }
    [MaxLength(100)] public string? MiddleName { get; set; }
}

/// <summary>Table: PdsChildren.</summary>
public class PdsChild : UserOwnedEntity
{
    [MaxLength(150)] public string ChildName { get; set; } = string.Empty;
    public DateOnly? DateOfBirth { get; set; }
}

/// <summary>Table: PdsEducation. Section III.</summary>
public class PdsEducation : UserOwnedEntity
{
    /// <summary>Elementary, Secondary, Vocational/Trade Course, College, Graduate Studies.</summary>
    [MaxLength(30)] public string Level { get; set; } = string.Empty;

    /// <summary>DepEd School ID when the school is in the Schools reference table.</summary>
    public int? SchoolId { get; set; }
    public School? School { get; set; }

    [MaxLength(255)] public string SchoolName { get; set; } = string.Empty;
    [MaxLength(255)] public string? DegreeCourse { get; set; }

    /// <summary>Year or date as written on the form.</summary>
    [MaxLength(20)] public string? PeriodFrom { get; set; }
    [MaxLength(20)] public string? PeriodTo { get; set; }

    [MaxLength(100)] public string? HighestLevelUnitsEarned { get; set; }
    [MaxLength(10)] public string? YearGraduated { get; set; }
    [MaxLength(255)] public string? ScholarshipAcademicHonors { get; set; }
}

/// <summary>Table: PdsEligibility. Section IV.</summary>
public class PdsEligibility : UserOwnedEntity
{
    [MaxLength(255)] public string CareerService { get; set; } = string.Empty;
    [MaxLength(20)] public string? Rating { get; set; }
    public DateOnly? DateOfExamination { get; set; }
    [MaxLength(255)] public string? PlaceOfExamination { get; set; }
    [MaxLength(50)] public string? LicenseNumber { get; set; }
    public DateOnly? LicenseValidityDate { get; set; }
}

/// <summary>Table: PdsWorkExperience. Section V.</summary>
public class PdsWorkExperience : UserOwnedEntity
{
    public DateOnly DateFrom { get; set; }

    /// <summary>NULL = PRESENT.</summary>
    public DateOnly? DateTo { get; set; }

    [MaxLength(255)] public string PositionTitle { get; set; } = string.Empty;
    [MaxLength(255)] public string DepartmentAgencyOffice { get; set; } = string.Empty;
    public decimal? MonthlySalary { get; set; }

    /// <summary>e.g. "11-1".</summary>
    [MaxLength(20)] public string? SalaryGradeStep { get; set; }

    [MaxLength(50)] public string? StatusOfAppointment { get; set; }
    public bool GovtService { get; set; }
}

/// <summary>Table: PdsVoluntaryWork. Section VI.</summary>
public class PdsVoluntaryWork : UserOwnedEntity
{
    [MaxLength(500)] public string OrganizationNameAddress { get; set; } = string.Empty;
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public decimal? NumberOfHours { get; set; }
    [MaxLength(255)] public string? PositionNatureOfWork { get; set; }
}

/// <summary>Table: PdsLearningDevelopment. Section VII.</summary>
public class PdsLearningDevelopment : UserOwnedEntity
{
    [MaxLength(500)] public string TitleOfLearningProgram { get; set; } = string.Empty;
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public decimal? NumberOfHours { get; set; }

    /// <summary>Managerial, Supervisory, Technical, etc.</summary>
    [MaxLength(50)] public string? TypeOfLd { get; set; }

    [MaxLength(255)] public string? ConductedSponsoredBy { get; set; }

    /// <summary>Uploaded certificate (image or PDF).</summary>
    public byte[]? ProofOfCompletion { get; set; }

    /// <summary>Uploaded invitation/memo (image or PDF).</summary>
    public byte[]? ProofOfInvitation { get; set; }
}

/// <summary>Table: PdsOtherInformation. Section VIII.</summary>
public class PdsOtherInformation : UserOwnedEntity
{
    [MaxLength(255)] public string? SpecialSkillsHobbies { get; set; }
    [MaxLength(255)] public string? NonAcademicDistinctions { get; set; }
    [MaxLength(255)] public string? MembershipInAssociation { get; set; }
}

/// <summary>Table: PdsQuestionnaire (1:1 with Users). Questions 34-40.</summary>
public class PdsQuestionnaire : UserOwnedEntity
{
    public bool Q34A { get; set; }
    public bool Q34B { get; set; }
    [MaxLength(500)] public string? Q34Details { get; set; }

    public bool Q35A { get; set; }
    [MaxLength(500)] public string? Q35ADetails { get; set; }
    public bool Q35B { get; set; }
    [MaxLength(500)] public string? Q35BDetails { get; set; }
    public DateOnly? Q35BDateFiled { get; set; }
    [MaxLength(255)] public string? Q35BCaseStatus { get; set; }

    public bool Q36 { get; set; }
    [MaxLength(500)] public string? Q36Details { get; set; }

    public bool Q37 { get; set; }
    [MaxLength(500)] public string? Q37Details { get; set; }

    public bool Q38A { get; set; }
    [MaxLength(500)] public string? Q38ADetails { get; set; }
    public bool Q38B { get; set; }
    [MaxLength(500)] public string? Q38BDetails { get; set; }

    public bool Q39 { get; set; }
    [MaxLength(500)] public string? Q39Details { get; set; }

    public bool Q40A { get; set; }
    [MaxLength(255)] public string? Q40ADetails { get; set; }
    public bool Q40B { get; set; }
    [MaxLength(255)] public string? Q40BDetails { get; set; }
    public bool Q40C { get; set; }
    [MaxLength(255)] public string? Q40CDetails { get; set; }
}

/// <summary>Table: PdsReferences. Exactly three non-relatives (enforced in the PDS service).</summary>
public class PdsReference : UserOwnedEntity
{
    [MaxLength(150)] public string Name { get; set; } = string.Empty;
    [MaxLength(255)] public string? Address { get; set; }
    [MaxLength(50)] public string? TelephoneNo { get; set; }
}

/// <summary>Table: PdsPage4Details (1:1 with Users). Government ID, photo, thumbmark, signature.</summary>
public class PdsPage4Details : UserOwnedEntity
{
    [MaxLength(100)] public string? GovIssuedId { get; set; }
    [MaxLength(100)] public string? IdLicensePassportNo { get; set; }
    [MaxLength(255)] public string? DatePlaceOfIssuance { get; set; }
    public byte[]? PassportPhoto { get; set; }
    public byte[]? RightThumbmark { get; set; }
    public byte[]? ESignature { get; set; }
    public DateOnly? DateAccomplished { get; set; }
}
