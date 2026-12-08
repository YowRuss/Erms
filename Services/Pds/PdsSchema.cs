namespace Erms.Services.Pds;

public enum PdsFieldType { Text, Date, Decimal, Money, Select, YesNo, Country, Psgc, School }

public sealed record PdsOption(string Value, string Label);

/// <summary>One input on the PDS. Name = entity property; the form posts it as Prefix[Name].</summary>
public sealed record PdsField(string Name, string Label)
{
    public PdsFieldType Type { get; init; } = PdsFieldType.Text;
    public bool Required { get; init; }
    public int MaxLength { get; init; } = 255;
    public bool Upper { get; init; }
    public IReadOnlyList<PdsOption>? Options { get; init; }
    public string Span { get; init; } = "sm:col-span-6 lg:col-span-4";
    public string? Hint { get; init; }
    public string? PsgcLevel { get; init; }
    public string? ShowIf { get; init; }

    /// <summary>What a blank value prints as (CS Form 212 says N/A; "To" of the current job says PRESENT).</summary>
    public string Blank { get; init; } = "N/A";
}

/// <summary>A block of single-value fields (e.g. residential address), posted as Prefix[Field].</summary>
public sealed record PdsGroup(string Key, string Title, string Prefix, IReadOnlyList<PdsField> Fields)
{
    public string? Note { get; init; }
    public string? ShowIf { get; init; }
    public bool Psgc => Fields.Any(f => f.Type == PdsFieldType.Psgc);
}

/// <summary>A repeating section (children, education, work…), posted as Prefix[i][Field].</summary>
public sealed record PdsListSection(string Key, string Title, string Prefix, IReadOnlyList<PdsField> Fields)
{
    public string RowLabel { get; init; } = "Entry";
    public string AddLabel { get; init; } = "Add entry";
    public int MaxRows { get; init; } = 40;
    public int? FixedRows { get; init; }
    public bool StartWithBlankRow { get; init; }
    public bool NewestFirst { get; init; }
    public string? Hint { get; init; }
}

public sealed record PdsTab(string Key, string Number, string Title, string Hint);

public sealed record PdsQuestion(string Number, string Field, string Text)
{
    public string? Intro { get; init; }
    public string? DetailsField { get; init; }
    public string DetailsLabel { get; init; } = "If YES, give details";
    public int DetailsMaxLength { get; init; } = 500;

    /// <summary>Details are required when any of these answers is Yes (defaults to this question).</summary>
    public IReadOnlyList<string>? DetailsWhen { get; init; }
    public IReadOnlyList<PdsField> Extra { get; init; } = [];
}

/// <summary>CS Form 212 (Revised 2026) layout as data, so forms, validation, read-only views and the Excel export share one definition.</summary>
public static class PdsSchema
{
    private static IReadOnlyList<PdsOption> Opts(params string[] values) => values.Select(v => new PdsOption(v, v)).ToList();

    public static readonly IReadOnlyList<PdsOption> YesNoOptions = [new("true", "Yes"), new("false", "No")];

    public static readonly IReadOnlyList<PdsTab> Tabs =
    [
        new("personal", "I", "Personal information", "Birth details, citizenship, government IDs, addresses and contact numbers."),
        new("family", "II", "Family background", "Spouse, parents and children. Leave spouse blank if not applicable."),
        new("education", "III", "Educational background", "Start with elementary. Add one entry per school level attended."),
        new("eligibility", "IV", "Civil service eligibility", "Career service, RA 1080 (board/bar), and other eligibilities."),
        new("work", "V", "Work experience", "Include your current position. Most recent first; leave “To” blank for present."),
        new("training", "VI", "Learning & development", "L&D interventions and training programs attended, most recent first."),
        new("voluntary", "VII", "Voluntary work", "Involvement in civic, non-government, people or voluntary organizations."),
        new("other", "VIII", "Other information", "Special skills, distinctions and memberships."),
        new("questions", "34–40", "Questions", "Answer every question. Give details for each YES."),
        new("references", "41", "References", "Exactly three persons not related to you by consanguinity or affinity."),
        new("page4", "42", "ID, photo & signature", "Government-issued ID, passport photo, right thumbmark and signature."),
    ];

    // ------------------------------------------------------------------ I. Personal information (prefix "Personal")

    private const string Third = "sm:col-span-6 lg:col-span-4";
    private const string Quarter = "sm:col-span-6 lg:col-span-3";

    public static readonly IReadOnlyList<PdsGroup> PersonalGroups =
    [
        new("birth", "Birth and physical details", "Personal",
        [
            new("DateOfBirth", "Date of birth") { Type = PdsFieldType.Date, Required = true, Span = Quarter },
            new("PlaceOfBirth", "Place of birth") { Required = true, Span = Quarter },
            new("Sex", "Sex at birth") { Type = PdsFieldType.Select, Required = true, Options = [new("1", "Male"), new("0", "Female")], Span = Quarter },
            new("CivilStatus", "Civil status") { Type = PdsFieldType.Select, Required = true, Options = [.. Opts("Single", "Married", "Widowed", "Separated"), new("Others", "Other/s")], Span = Quarter },
            new("CivilStatusOther", "Other civil status (specify)") { MaxLength = 50, Span = Third, ShowIf = "Personal[CivilStatus]=Others" },
            new("Height", "Height (m)") { Type = PdsFieldType.Decimal, Hint = "e.g. 1.65", Span = Quarter },
            new("Weight", "Weight (kg)") { Type = PdsFieldType.Decimal, Span = Quarter },
            new("BloodType", "Blood type") { Type = PdsFieldType.Select, Options = Opts("A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-"), Span = Quarter },
        ]) { Note = "New accounts start with 01/01/2000 and Female. Please correct them." },

        new("citizenship", "Citizenship", "Personal",
        [
            new("Citizenship", "Citizenship") { Type = PdsFieldType.Select, Required = true, Options = [new("1", "Filipino"), new("2", "Dual citizenship")], Span = Third },
            new("CitizenshipType", "Dual citizenship by") { Type = PdsFieldType.Select, Options = Opts("By Birth", "By Naturalization"), Span = Third, ShowIf = "Personal[Citizenship]=2" },
            new("CountryId", "Other country") { Type = PdsFieldType.Country, Span = Third, ShowIf = "Personal[Citizenship]=2" },
        ]),

        new("ids", "Government ID numbers", "Personal",
        [
            new("UmidNo", "UMID ID No.") { MaxLength = 30, Span = Third },
            new("PagibigNo", "PAG-IBIG ID No.") { MaxLength = 30, Span = Third },
            new("PhilhealthNo", "PhilHealth No.") { MaxLength = 30, Span = Third },
            new("PhilsysCardNo", "PhilSys Card No. (PCN)") { MaxLength = 30, Span = Third },
            new("TinNo", "TIN No.") { MaxLength = 30, Span = Third },
            new("AgencyEmployeeNo", "Agency Employee No.") { MaxLength = 30, Span = Third },
        ]),

        new("residential", "Residential address", "Personal", Address("Res", required: true)),

        new("permanent", "Permanent address", "Personal", Address("Perm", required: false)) { ShowIf = "sameAsResidential=false" },

        new("contact", "Contact details", "Personal",
        [
            new("TelephoneNo", "Telephone No.") { MaxLength = 30, Span = Third },
            new("MobileNo", "Mobile No.") { MaxLength = 30, Span = Third, Hint = "Mobile No. or e-mail is required." },
            new("EmailAddress", "E-mail address") { MaxLength = 150, Span = Third },
        ]),
    ];

    private static IReadOnlyList<PdsField> Address(string p, bool required) =>
    [
        new($"{p}HouseNo", "House / Block / Lot No.") { MaxLength = 100, Span = Third },
        new($"{p}Street", "Street") { MaxLength = 150, Span = Third },
        new($"{p}Subdivision", "Subdivision / Village") { MaxLength = 150, Span = "sm:col-span-12 lg:col-span-4" },
        new($"{p}Region", "Region") { Type = PdsFieldType.Psgc, PsgcLevel = "region", Required = required, MaxLength = 150, Span = Quarter },
        new($"{p}Province", "Province") { Type = PdsFieldType.Psgc, PsgcLevel = "province", MaxLength = 150, Span = Quarter },
        new($"{p}City", "City / Municipality") { Type = PdsFieldType.Psgc, PsgcLevel = "city", Required = required, MaxLength = 150, Span = Quarter },
        new($"{p}Barangay", "Barangay") { Type = PdsFieldType.Psgc, PsgcLevel = "barangay", MaxLength = 150, Span = Quarter },
        new($"{p}Zipcode", "ZIP code") { MaxLength = 10, Span = Quarter },
    ];

    // ------------------------------------------------------------------ II. Family background

    private static IReadOnlyList<PdsField> NameFields(bool extension) =>
    [
        new("Surname", "Surname") { Upper = true, MaxLength = 100, Span = Quarter },
        new("FirstName", "First name") { Upper = true, MaxLength = 100, Span = Quarter },
        new("MiddleName", "Middle name") { Upper = true, MaxLength = 100, Span = Quarter },
        .. extension ? [new PdsField("NameExtension", "Name extension (Jr., Sr.)") { Upper = true, MaxLength = 20, Span = Quarter }] : Array.Empty<PdsField>(),
    ];

    public static readonly PdsGroup SpouseGroup = new("spouse", "Spouse", "Spouse",
    [
        .. NameFields(extension: true),
        new("Occupation", "Occupation") { MaxLength = 150, Span = Quarter },
        new("EmployerBusinessName", "Employer / business name") { Span = Quarter },
        new("BusinessAddress", "Business address") { Span = Quarter },
        new("TelephoneNo", "Telephone No.") { MaxLength = 30, Span = Quarter },
    ])
    { Note = "Leave blank if not applicable." };

    public static readonly PdsGroup FatherGroup = new("father", "Father", "Father", NameFields(extension: true));

    public static readonly PdsGroup MotherGroup = new("mother", "Mother's maiden name", "Mother", NameFields(extension: false));

    public static readonly PdsListSection Children = new("children", "Children", "Children",
    [
        new("ChildName", "Full name") { Required = true, Upper = true, MaxLength = 150, Span = "sm:col-span-8" },
        new("DateOfBirth", "Date of birth") { Type = PdsFieldType.Date, Span = "sm:col-span-4" },
    ])
    { RowLabel = "Child", AddLabel = "Add child", MaxRows = 20 };

    // ------------------------------------------------------------------ III–VIII and references (prefix "Rows")

    public static readonly IReadOnlyList<PdsListSection> Lists =
    [
        new("education", "Educational background", "Rows",
        [
            new("Level", "Level") { Type = PdsFieldType.Select, Required = true, Options = Opts("Elementary", "Secondary", "Vocational / Trade Course", "College", "Graduate Studies"), Span = "sm:col-span-4" },
            new("SchoolName", "Name of school (write in full)") { Type = PdsFieldType.School, Required = true, Span = "sm:col-span-8" },
            new("DegreeCourse", "Basic education / degree / course") { Span = "sm:col-span-6" },
            new("PeriodFrom", "Period from (year)") { MaxLength = 20, Span = "sm:col-span-3" },
            new("PeriodTo", "Period to (year)") { MaxLength = 20, Span = "sm:col-span-3" },
            new("HighestLevelUnitsEarned", "Highest level / units earned") { MaxLength = 100, Span = "sm:col-span-4", Hint = "If not graduated." },
            new("YearGraduated", "Year graduated") { MaxLength = 10, Span = "sm:col-span-3" },
            new("ScholarshipAcademicHonors", "Scholarship / academic honors") { Span = "sm:col-span-5" },
        ]) { RowLabel = "School", AddLabel = "Add school", StartWithBlankRow = true, MaxRows = 20 },

        new("eligibility", "Civil service eligibility", "Rows",
        [
            new("CareerService", "Eligibility") { Required = true, Span = "sm:col-span-8", Hint = "Career service, RA 1080 (board/bar) under special laws, CES/CSEE, barangay eligibility, driver's license." },
            new("Rating", "Rating (if applicable)") { MaxLength = 20, Span = "sm:col-span-4" },
            new("DateOfExamination", "Date of exam / conferment") { Type = PdsFieldType.Date, Span = "sm:col-span-4" },
            new("PlaceOfExamination", "Place of exam / conferment") { Span = "sm:col-span-8" },
            new("LicenseNumber", "License number (if applicable)") { MaxLength = 50, Span = "sm:col-span-6" },
            new("LicenseValidityDate", "License valid until") { Type = PdsFieldType.Date, Span = "sm:col-span-6" },
        ]) { RowLabel = "Eligibility", AddLabel = "Add eligibility", MaxRows = 20 },

        new("work", "Work experience", "Rows",
        [
            new("DateFrom", "From") { Type = PdsFieldType.Date, Required = true, Span = "sm:col-span-3" },
            new("DateTo", "To") { Type = PdsFieldType.Date, Span = "sm:col-span-3", Hint = "Leave blank if present.", Blank = "PRESENT" },
            new("PositionTitle", "Position title (write in full)") { Required = true, Span = "sm:col-span-6" },
            new("DepartmentAgencyOffice", "Department / agency / office / company") { Required = true, Span = "sm:col-span-6" },
            new("MonthlySalary", "Monthly salary") { Type = PdsFieldType.Money, Span = "sm:col-span-3", Hint = "e.g. 27,000.00" },
            new("SalaryGradeStep", "Salary/job/pay grade & step") { MaxLength = 20, Span = "sm:col-span-3", Hint = "Format 00-0, e.g. 11-1 (if applicable)." },
            new("StatusOfAppointment", "Status of appointment") { Type = PdsFieldType.Select, Options = Opts("Permanent", "Temporary", "Substitute", "Coterminous", "Casual", "Contractual", "Job Order", "Contract of Service"), Span = "sm:col-span-6" },
            new("GovtService", "Government service?") { Type = PdsFieldType.YesNo, Required = true, Span = "sm:col-span-6" },
        ]) { RowLabel = "Position", AddLabel = "Add position", NewestFirst = true },

        new("voluntary", "Voluntary work", "Rows",
        [
            new("OrganizationNameAddress", "Name & address of organization") { Required = true, MaxLength = 500, Span = "sm:col-span-12" },
            new("DateFrom", "From") { Type = PdsFieldType.Date, Span = "sm:col-span-3" },
            new("DateTo", "To") { Type = PdsFieldType.Date, Span = "sm:col-span-3" },
            new("NumberOfHours", "Number of hours") { Type = PdsFieldType.Decimal, Span = "sm:col-span-2" },
            new("PositionNatureOfWork", "Position / nature of work") { Span = "sm:col-span-4" },
        ]) { RowLabel = "Organization", AddLabel = "Add voluntary work", NewestFirst = true },

        new("training", "Learning & development", "Rows",
        [
            new("TitleOfLearningProgram", "Title of training / L&D program") { Required = true, MaxLength = 500, Span = "sm:col-span-12" },
            new("DateFrom", "From") { Type = PdsFieldType.Date, Required = true, Span = "sm:col-span-3" },
            new("DateTo", "To") { Type = PdsFieldType.Date, Span = "sm:col-span-3" },
            new("NumberOfHours", "Number of hours") { Type = PdsFieldType.Decimal, Span = "sm:col-span-2" },
            new("TypeOfLd", "Type of L&D") { Type = PdsFieldType.Select, MaxLength = 50, Options = Opts("Managerial", "Supervisory", "Technical", "Foundation", "Others"), Span = "sm:col-span-4" },
            new("ConductedSponsoredBy", "Conducted / sponsored by") { Span = "sm:col-span-12" },
        ]) { RowLabel = "Training", AddLabel = "Add training", NewestFirst = true, MaxRows = 100 },

        new("other", "Other information", "Rows",
        [
            new("SpecialSkillsHobbies", "Special skills and hobbies") { Span = "sm:col-span-4" },
            new("NonAcademicDistinctions", "Non-academic distinctions / recognition") { Span = "sm:col-span-4" },
            new("MembershipInAssociation", "Membership in association / organization") { Span = "sm:col-span-4" },
        ]) { RowLabel = "Item", AddLabel = "Add item", MaxRows = 20 },

        new("references", "References", "Rows",
        [
            new("Name", "Name") { Required = true, Upper = true, MaxLength = 150, Span = "sm:col-span-4" },
            new("Address", "Office / residential address") { Required = true, Span = "sm:col-span-5" },
            new("TelephoneNo", "Contact no. and/or e-mail") { Required = true, MaxLength = 100, Span = "sm:col-span-3" },
        ]) { RowLabel = "Reference", FixedRows = 3, MaxRows = 3 },
    ];

    public static PdsListSection? List(string key) => Lists.FirstOrDefault(l => l.Key == key);

    // ------------------------------------------------------------------ Questions 34–40 (prefix "Questions")

    public static readonly IReadOnlyList<PdsQuestion> Questions =
    [
        new("34a", "Q34A", "a. within the third degree?")
        {
            Intro = "34. Are you related by consanguinity or affinity to the appointing or recommending authority, or to the chief of bureau or office or to the person who has immediate supervision over you in the Office, Bureau or Department where you will be appointed,",
        },
        new("34b", "Q34B", "b. within the fourth degree (for Local Government Unit – Career Employees)?")
        {
            DetailsField = "Q34Details", DetailsWhen = ["Q34A", "Q34B"],
        },
        new("35a", "Q35A", "35. a. Have you ever been found guilty of any administrative offense?") { DetailsField = "Q35ADetails" },
        new("35b", "Q35B", "b. Have you been criminally charged before any court?")
        {
            DetailsField = "Q35BDetails",
            Extra =
            [
                new("Q35BDateFiled", "Date filed") { Type = PdsFieldType.Date, Span = "sm:col-span-4" },
                new("Q35BCaseStatus", "Status of case/s") { Span = "sm:col-span-8" },
            ],
        },
        new("36", "Q36", "36. Have you ever been convicted of any crime or violation of any law, decree, ordinance or regulation by any court or tribunal?") { DetailsField = "Q36Details" },
        new("37", "Q37", "37. Have you ever been separated from the service in any of the following modes: resignation, retirement, dropped from the rolls, dismissal, termination, end of term, finished contract or phased out (abolition) in the public or private sector?") { DetailsField = "Q37Details" },
        new("38a", "Q38A", "38. a. Have you ever been a candidate in a national or local election held within the last year (except Barangay election)?") { DetailsField = "Q38ADetails" },
        new("38b", "Q38B", "b. Have you resigned from the government service during the three (3)-month period before the last election to promote/actively campaign for a national or local candidate?") { DetailsField = "Q38BDetails" },
        new("39", "Q39", "39. Have you acquired the status of an immigrant or permanent resident of another country?") { DetailsField = "Q39Details", DetailsLabel = "If YES, give details (country)" },
        new("40a", "Q40A", "a. Are you a member of any indigenous group?")
        {
            Intro = "40. Pursuant to: (a) Indigenous People's Act (RA 8371); (b) Magna Carta for Disabled Persons (RA 7277, as amended); and (c) Expanded Solo Parents Welfare Act (RA 11861), please answer the following items:",
            DetailsField = "Q40ADetails", DetailsLabel = "If YES, please specify", DetailsMaxLength = 255,
        },
        new("40b", "Q40B", "b. Are you a person with disability?") { DetailsField = "Q40BDetails", DetailsLabel = "If YES, please specify ID No.", DetailsMaxLength = 255 },
        new("40c", "Q40C", "c. Are you a solo parent?") { DetailsField = "Q40CDetails", DetailsLabel = "If YES, please specify ID No.", DetailsMaxLength = 255 },
    ];

    // ------------------------------------------------------------------ Page 4 (prefix "Page4")

    public static readonly PdsGroup Page4Group = new("page4", "Government-issued ID", "Page4",
    [
        new("GovIssuedId", "Government-issued ID") { Required = true, MaxLength = 100, Span = "sm:col-span-6", Hint = "e.g. Passport, GSIS, SSS, PRC, Driver's License" },
        new("IdLicensePassportNo", "ID / license / passport No.") { Required = true, MaxLength = 100, Span = "sm:col-span-6" },
        new("DatePlaceOfIssuance", "Date / place of issuance") { Required = true, Span = "sm:col-span-6" },
        new("DateAccomplished", "Date accomplished") { Type = PdsFieldType.Date, Required = true, Span = "sm:col-span-6" },
    ]);

    public static readonly IReadOnlyList<(string Kind, string Field, string Label, string Hint)> Images =
    [
        ("photo", "passportPhoto", "Passport-size photo", "Colored, 4.5 cm × 3.5 cm, taken within the last 6 months."),
        ("thumbmark", "rightThumbmark", "Right thumbmark", "Clear scan or photo of your right thumbmark."),
        ("signature", "eSignature", "Signature", "Sign on white paper and upload a clear image."),
    ];

    // ------------------------------------------------------------------ helpers (declared last: static fields initialise in order)

    public static readonly IReadOnlyList<PdsField> PersonalFields = PersonalGroups.SelectMany(g => g.Fields).ToList();

    public static PdsTab Tab(string? key) => Tabs.FirstOrDefault(t => t.Key == key) ?? Tabs[0];

    public static PdsTab? Next(PdsTab tab)
    {
        var i = Tabs.ToList().FindIndex(t => t.Key == tab.Key);
        return i >= 0 && i < Tabs.Count - 1 ? Tabs[i + 1] : null;
    }

    public static PdsTab? Previous(PdsTab tab)
    {
        var i = Tabs.ToList().FindIndex(t => t.Key == tab.Key);
        return i > 0 ? Tabs[i - 1] : null;
    }
}