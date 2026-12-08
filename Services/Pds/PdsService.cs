using System.Net.Mail;
using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Staff;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.Pds;

/// <summary>Everything on one employee's PDS (images as flags only; their bytes are served separately).</summary>
public sealed class PdsData
{
    public required int UserId { get; init; }

    // Section I names come from the account (Users) so they always match; HR corrects them there.
    public required string FirstName { get; init; }
    public string? MiddleName { get; init; }
    public required string LastName { get; init; }
    public string? Suffix { get; init; }

    public required PdsPersonalInfo Personal { get; init; }
    public bool HasPersonalRow { get; init; }
    public string? CountryName { get; init; }

    public PdsSpouse? Spouse { get; init; }
    public PdsFather? Father { get; init; }
    public PdsMother? Mother { get; init; }
    public required IReadOnlyList<PdsChild> Children { get; init; }

    public required IReadOnlyList<PdsEducation> Education { get; init; }
    public required IReadOnlyList<PdsEligibility> Eligibility { get; init; }
    public required IReadOnlyList<PdsWorkExperience> Work { get; init; }
    public required IReadOnlyList<PdsVoluntaryWork> Voluntary { get; init; }
    public required IReadOnlyList<PdsLearningDevelopment> Training { get; init; }
    public required IReadOnlyList<PdsOtherInformation> Other { get; init; }
    public required IReadOnlyList<PdsReference> References { get; init; }

    public PdsQuestionnaire? Questions { get; init; }
    public PdsPage4Details? Page4 { get; init; }
    public bool HasPhoto { get; init; }
    public bool HasThumbmark { get; init; }
    public bool HasSignature { get; init; }

    public IReadOnlyList<UserOwnedEntity> Rows(string listKey) => listKey switch
    {
        "children" => Children,
        "education" => Education,
        "eligibility" => Eligibility,
        "work" => Work,
        "voluntary" => Voluntary,
        "training" => Training,
        "other" => Other,
        "references" => References,
        _ => [],
    };

    public bool HasImage(string kind) => kind switch
    {
        "photo" => HasPhoto,
        "thumbmark" => HasThumbmark,
        "signature" => HasSignature,
        _ => false,
    };
}

public sealed record PdsTabState(ChecklistState State, string Summary);

public sealed record PdsEvaluation(
    IReadOnlyList<PdsChecklistItem> Checklist,
    IReadOnlyDictionary<string, PdsTabState> Tabs,
    bool IsComplete)
{
    public int RequiredTotal => Checklist.Count(i => i.Required);
    public int RequiredDone => Checklist.Count(i => i.Required && i.State == ChecklistState.Done);
    public IEnumerable<PdsChecklistItem> Missing => Checklist.Where(i => i.State == ChecklistState.Missing);
}

public interface IPdsService
{
    Task<PdsData?> LoadAsync(int userId, CancellationToken ct = default);
    PdsEvaluation Evaluate(PdsData data);
    Task<IReadOnlyList<PdsChecklistItem>> GetChecklistAsync(int userId, CancellationToken ct = default);

    /// <summary>Builds the tabbed PDS page. HR/Admin get it read-only; only the owner edits.</summary>
    Task<PdsWorkspaceViewModel?> BuildWorkspaceAsync(int userId, string? tab, bool readOnly,
        Func<string, string> tabUrl, Func<string, string> imageUrl, CancellationToken ct = default);

    Task<ServiceResult> SavePersonalAsync(int userId, IReadOnlyDictionary<string, string?> values, bool sameAsResidential, CancellationToken ct = default);

    /// <summary>
    /// Items 19-21 and the residential address only, for the profile page. Deliberately NOT
    /// SavePersonalAsync: that one copies every personal field off a fresh object, so a partial
    /// post would blank the rest of the employee's PDS.
    /// </summary>
    Task<ServiceResult> UpdateContactAsync(int userId, ProfileContactForm form, CancellationToken ct = default);

    Task<ServiceResult> SaveFamilyAsync(int userId,
        IReadOnlyDictionary<string, string?> spouse,
        IReadOnlyDictionary<string, string?> father,
        IReadOnlyDictionary<string, string?> mother,
        IReadOnlyList<IReadOnlyDictionary<string, string?>> children,
        CancellationToken ct = default);

    /// <summary>education, eligibility, work, voluntary, training, other or references.</summary>
    Task<ServiceResult> SaveListAsync(int userId, string listKey, IReadOnlyList<IReadOnlyDictionary<string, string?>> rows, CancellationToken ct = default);

    Task<ServiceResult> SaveQuestionsAsync(int userId, IReadOnlyDictionary<string, string?> answers, CancellationToken ct = default);

    /// <summary>Text fields plus optional new images keyed photo / thumbmark / signature.</summary>
    Task<ServiceResult> SavePage4Async(int userId, IReadOnlyDictionary<string, string?> values,
        IReadOnlyDictionary<string, IFormFile?> images, CancellationToken ct = default);

    Task<(byte[] Bytes, string ContentType)?> GetImageAsync(int userId, string kind, CancellationToken ct = default);
}

public sealed class PdsService(ErmsDbContext db, IAppClock clock, ILogger<PdsService> logger) : IPdsService
{
    public const long MaxImageBytes = 2 * 1024 * 1024;

    private static readonly string[] EducationLevels =
        ["Elementary", "Secondary", "Vocational / Trade Course", "College", "Graduate Studies"];

    // ------------------------------------------------------------------ read

    public async Task<PdsData?> LoadAsync(int userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.RoleId == RoleIds.Employee)
            .Select(u => new { u.FirstName, u.MiddleName, u.LastName, u.Suffix, u.Email })
            .FirstOrDefaultAsync(ct);

        if (user is null)
        {
            return null;
        }

        var personal = await db.PdsPersonalInfo.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        var countryName = personal?.CountryId is int countryId
            ? await db.Countries.AsNoTracking().Where(c => c.Id == countryId).Select(c => c.Name).FirstOrDefaultAsync(ct)
            : null;

        var education = await db.PdsEducation.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(ct);

        // Never load the L&D proof blobs or the Page 4 images here.
        var training = await db.PdsLearningDevelopment.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.DateFrom).ThenByDescending(x => x.Id)
            .Select(x => new PdsLearningDevelopment
            {
                Id = x.Id,
                UserId = x.UserId,
                TitleOfLearningProgram = x.TitleOfLearningProgram,
                DateFrom = x.DateFrom,
                DateTo = x.DateTo,
                NumberOfHours = x.NumberOfHours,
                TypeOfLd = x.TypeOfLd,
                ConductedSponsoredBy = x.ConductedSponsoredBy,
            })
            .ToListAsync(ct);

        var page4 = await db.PdsPage4Details.AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => new
            {
                Row = new PdsPage4Details
                {
                    Id = x.Id,
                    UserId = x.UserId,
                    GovIssuedId = x.GovIssuedId,
                    IdLicensePassportNo = x.IdLicensePassportNo,
                    DatePlaceOfIssuance = x.DatePlaceOfIssuance,
                    DateAccomplished = x.DateAccomplished,
                },
                HasPhoto = x.PassportPhoto != null,
                HasThumbmark = x.RightThumbmark != null,
                HasSignature = x.ESignature != null,
            })
            .FirstOrDefaultAsync(ct);

        return new PdsData
        {
            UserId = userId,
            FirstName = user.FirstName,
            MiddleName = user.MiddleName,
            LastName = user.LastName,
            Suffix = user.Suffix,
            Personal = personal ?? new PdsPersonalInfo
            {
                UserId = userId,
                FirstName = user.FirstName,
                MiddleName = user.MiddleName,
                LastName = user.LastName,
                NameExtension = user.Suffix,
                EmailAddress = user.Email,
            },
            HasPersonalRow = personal is not null,
            CountryName = countryName,
            Spouse = await db.PdsSpouses.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct),
            Father = await db.PdsFathers.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct),
            Mother = await db.PdsMothers.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct),
            Children = await db.PdsChildren.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(ct),
            Education = education.OrderBy(e => LevelRank(e.Level)).ThenBy(e => e.Id).ToList(),
            Eligibility = await db.PdsEligibility.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(ct),
            Work = await db.PdsWorkExperience.AsNoTracking().Where(x => x.UserId == userId)
                .OrderByDescending(x => x.DateFrom).ThenByDescending(x => x.Id).ToListAsync(ct),
            Voluntary = await db.PdsVoluntaryWork.AsNoTracking().Where(x => x.UserId == userId)
                .OrderByDescending(x => x.DateFrom).ThenByDescending(x => x.Id).ToListAsync(ct),
            Training = training,
            Other = await db.PdsOtherInformation.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(ct),
            References = await db.PdsReferences.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(ct),
            Questions = await db.PdsQuestionnaire.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct),
            Page4 = page4?.Row,
            HasPhoto = page4?.HasPhoto ?? false,
            HasThumbmark = page4?.HasThumbmark ?? false,
            HasSignature = page4?.HasSignature ?? false,
        };
    }

    private static int LevelRank(string level)
    {
        var i = Array.IndexOf(EducationLevels, level);
        return i < 0 ? EducationLevels.Length : i;
    }

    /// <summary>
    /// Complete = Section I core fields, at least one school, all of questions 34–40, three references,
    /// and Page 4 (ID details, photo, thumbmark, signature). Everything else is optional on CS Form 212.
    /// </summary>
    public PdsEvaluation Evaluate(PdsData d)
    {
        static string Entries(int n) => n == 0 ? "None recorded" : n == 1 ? "1 entry" : $"{n} entries";
        static ChecklistState Need(bool ok) => ok ? ChecklistState.Done : ChecklistState.Missing;
        static ChecklistState Opt(bool ok) => ok ? ChecklistState.Done : ChecklistState.Optional;
        static bool Has(string? s) => !string.IsNullOrWhiteSpace(s);

        var p = d.Personal;
        var personalMissing = new List<string>();
        if (!d.HasPersonalRow || !Has(p.PlaceOfBirth)) personalMissing.Add("place of birth");
        if (!Has(p.CivilStatus) || (p.CivilStatus == "Others" && !Has(p.CivilStatusOther))) personalMissing.Add("civil status");
        if (p.Citizenship == 2 && (!Has(p.CitizenshipType) || p.CountryId is null)) personalMissing.Add("dual citizenship details");
        if (!Has(p.ResRegion) || !Has(p.ResCity)) personalMissing.Add("residential address");
        if (!Has(p.MobileNo) && !Has(p.EmailAddress)) personalMissing.Add("mobile no. or e-mail");

        var parents = (d.Father is not null ? 1 : 0) + (d.Mother is not null ? 1 : 0);

        var page4Missing = new List<string>();
        if (d.Page4 is null || !Has(d.Page4.GovIssuedId) || !Has(d.Page4.IdLicensePassportNo) || !Has(d.Page4.DatePlaceOfIssuance))
            page4Missing.Add("ID details");
        if (d.Page4?.DateAccomplished is null) page4Missing.Add("date accomplished");
        if (!d.HasPhoto) page4Missing.Add("photo");
        if (!d.HasThumbmark) page4Missing.Add("thumbmark");
        if (!d.HasSignature) page4Missing.Add("signature");

        var personal = new PdsChecklistItem("I", "Personal information",
            personalMissing.Count == 0 ? "Filled" : $"Missing {string.Join(", ", personalMissing)}", Need(personalMissing.Count == 0), true);
        var spouse = new PdsChecklistItem("II", "Spouse", d.Spouse is null ? "None recorded" : "Recorded", Opt(d.Spouse is not null));
        var parentsItem = new PdsChecklistItem("II", "Parents", $"{parents} of 2 recorded", Opt(parents == 2));
        var children = new PdsChecklistItem("II", "Children", Entries(d.Children.Count), Opt(d.Children.Count > 0));
        var education = new PdsChecklistItem("III", "Educational background", Entries(d.Education.Count), Need(d.Education.Count > 0), true);
        var eligibility = new PdsChecklistItem("IV", "Civil service eligibility", Entries(d.Eligibility.Count), Opt(d.Eligibility.Count > 0));
        var work = new PdsChecklistItem("V", "Work experience", Entries(d.Work.Count), Opt(d.Work.Count > 0));
        var training = new PdsChecklistItem("VI", "Learning & development", Entries(d.Training.Count), Opt(d.Training.Count > 0));
        var voluntary = new PdsChecklistItem("VII", "Voluntary work", Entries(d.Voluntary.Count), Opt(d.Voluntary.Count > 0));
        var other = new PdsChecklistItem("VIII", "Other information", Entries(d.Other.Count), Opt(d.Other.Count > 0));
        var questions = new PdsChecklistItem("34–40", "Questions 34–40", d.Questions is null ? "Not answered" : "Answered", Need(d.Questions is not null), true);
        var references = new PdsChecklistItem("41", "References (3 non-relatives)", $"{d.References.Count} of 3", Need(d.References.Count == 3), true);
        var page4 = new PdsChecklistItem("42", "Government ID, photo, thumbmark, signature",
            page4Missing.Count == 0 ? "Complete" : $"Missing {string.Join(", ", page4Missing)}", Need(page4Missing.Count == 0), true);

        var checklist = new[] { personal, spouse, parentsItem, children, education, eligibility, work, training, voluntary, other, questions, references, page4 };

        var familyCount = (d.Spouse is not null ? 1 : 0) + parents + d.Children.Count;
        var tabs = new Dictionary<string, PdsTabState>
        {
            ["personal"] = new(personal.State, personal.Value),
            ["family"] = new(Opt(familyCount > 0), familyCount == 0 ? "None recorded" : $"{parents} of 2 parents · {d.Children.Count} {(d.Children.Count == 1 ? "child" : "children")}"),
            ["education"] = new(education.State, education.Value),
            ["eligibility"] = new(eligibility.State, eligibility.Value),
            ["work"] = new(work.State, work.Value),
            ["voluntary"] = new(voluntary.State, voluntary.Value),
            ["training"] = new(training.State, training.Value),
            ["other"] = new(other.State, other.Value),
            ["questions"] = new(questions.State, questions.Value),
            ["references"] = new(references.State, references.Value),
            ["page4"] = new(page4.State, page4.Value),
        };

        return new PdsEvaluation(checklist, tabs, checklist.Where(i => i.Required).All(i => i.State == ChecklistState.Done));
    }

    public async Task<IReadOnlyList<PdsChecklistItem>> GetChecklistAsync(int userId, CancellationToken ct = default)
    {
        var data = await LoadAsync(userId, ct);
        return data is null ? [] : Evaluate(data).Checklist;
    }

    public async Task<PdsWorkspaceViewModel?> BuildWorkspaceAsync(int userId, string? tab, bool readOnly,
        Func<string, string> tabUrl, Func<string, string> imageUrl, CancellationToken ct = default)
    {
        var data = await LoadAsync(userId, ct);
        if (data is null)
        {
            return null;
        }

        var countries = await db.Countries.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CountryOption(c.Id, c.Name))
            .ToListAsync(ct);

        return new PdsWorkspaceViewModel
        {
            Data = data,
            Evaluation = Evaluate(data),
            ActiveTab = PdsSchema.Tab(tab),
            ReadOnly = readOnly,
            Countries = countries,
            TabUrl = tabUrl,
            ImageUrl = imageUrl,
        };
    }

    // ------------------------------------------------------------------ Section I

    public async Task<ServiceResult> SavePersonalAsync(int userId, IReadOnlyDictionary<string, string?> posted, bool sameAsResidential, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.RoleId == RoleIds.Employee)
            .Select(u => new { u.FirstName, u.MiddleName, u.LastName, u.Suffix })
            .FirstOrDefaultAsync(ct);
        if (user is null)
        {
            return ServiceResult.Fail("Your employee account was not found.");
        }

        var values = new Dictionary<string, string?>(posted, StringComparer.Ordinal);
        if (values.GetValueOrDefault("Citizenship") != "2")
        {
            values["CitizenshipType"] = null;
            values["CountryId"] = null;
        }

        if (values.GetValueOrDefault("CivilStatus") != "Others")
        {
            values["CivilStatusOther"] = null;
        }

        if (sameAsResidential)
        {
            foreach (var f in PdsSchema.PersonalFields.Where(f => f.Name.StartsWith("Perm", StringComparison.Ordinal)))
            {
                values[f.Name] = values.GetValueOrDefault("Res" + f.Name[4..]);
            }
        }

        var errors = new List<FieldError>();
        var countryIds = (await db.Countries.AsNoTracking().Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        var input = new PdsPersonalInfo();
        PdsBinder.Apply(input, PdsSchema.PersonalFields, values, "Personal", errors, countryIds);

        bool Ok(string field) => errors.All(e => e.Field != $"Personal[{field}]");

        if (Ok("DateOfBirth") && input.DateOfBirth > clock.Today)
        {
            errors.Add(new FieldError("Personal[DateOfBirth]", "Date of birth cannot be in the future."));
        }

        if (input.CivilStatus == "Others" && input.CivilStatusOther is null && Ok("CivilStatusOther"))
            errors.Add(new FieldError("Personal[CivilStatusOther]", "Specify the civil status."));

        if (input.Citizenship == 2)
        {
            if (input.CitizenshipType is null && Ok("CitizenshipType"))
                errors.Add(new FieldError("Personal[CitizenshipType]", "Choose whether dual citizenship is by birth or by naturalization."));
            if (input.CountryId is null && Ok("CountryId"))
                errors.Add(new FieldError("Personal[CountryId]", "Choose the other country of citizenship."));
        }

        if (input.Height is decimal h && (h < 0.5m || h > 2.5m))
            errors.Add(new FieldError("Personal[Height]", "Height is in metres, e.g. 1.65."));
        if (input.Weight is decimal w && (w < 2m || w > 400m))
            errors.Add(new FieldError("Personal[Weight]", "Weight is in kilograms, e.g. 58."));

        input.EmailAddress = ValidateContact(
            input.EmailAddress, input.MobileNo, f => $"Personal[{f}]", Ok, errors);

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await db.PdsPersonalInfo.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (row is null)
        {
            row = new PdsPersonalInfo { UserId = userId, Status = PdsStatuses.Draft };
            db.PdsPersonalInfo.Add(row);
        }

        PdsBinder.Copy(input, row, PdsSchema.PersonalFields.Select(f => f.Name));
        row.FirstName = user.FirstName;
        row.MiddleName = user.MiddleName;
        row.LastName = user.LastName;
        row.NameExtension = user.Suffix;

        await db.SaveChangesAsync(ct);
        await RecomputeStatusAsync(userId, ct);
        await tx.CommitAsync(ct);
        return ServiceResult.Ok("Personal information saved.");
    }

    /// <summary>
    /// The contact rules of items 19-21, shared by the PDS personal tab and the profile page so the
    /// two cannot drift apart. Returns the e-mail lower-cased, or unchanged when it did not parse.
    /// <paramref name="key"/> maps a field name to the key the posting page uses; <paramref name="ok"/>
    /// reports whether that field is still free of earlier errors.
    /// </summary>
    internal static string? ValidateContact(
        string? email, string? mobile, Func<string, string> key, Func<string, bool> ok, List<FieldError> errors)
    {
        if (email is not null)
        {
            if (!MailAddress.TryCreate(email, out var address) || address.Address != email || !email.Contains('.'))
            {
                errors.Add(new FieldError(key("EmailAddress"), "Enter a valid e-mail address."));
            }
            else
            {
                email = email.ToLowerInvariant();
            }
        }

        // The CSC form will not accept a PDS with no way to reach the employee.
        if (mobile is null && email is null && ok("MobileNo") && ok("EmailAddress"))
        {
            errors.Add(new FieldError(key("MobileNo"), "Give a mobile number or an e-mail address."));
        }

        return email;
    }

    public async Task<ServiceResult> UpdateContactAsync(int userId, ProfileContactForm form, CancellationToken ct = default)
    {
        // No row yet means the employee has not opened their PDS. Creating one here would leave a
        // half-built record with no date of birth, so send them to the PDS instead.
        var row = await db.PdsPersonalInfo.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (row is null)
        {
            return ServiceResult.Fail("Fill in your PDS personal information first, then your contact details can be edited here.");
        }

        var errors = new List<FieldError>();

        string? Field(string name, string? value, int maxLength)
        {
            var clean = NameText.Clean(value);
            if (clean is not null && clean.Length > maxLength)
            {
                errors.Add(new FieldError($"Contact.{name}", $"Keep this to {maxLength} characters or fewer."));
            }

            return clean;
        }

        var telephone = Field(nameof(form.TelephoneNo), form.TelephoneNo, 30);
        var mobile = Field(nameof(form.MobileNo), form.MobileNo, 30);
        var email = Field(nameof(form.EmailAddress), form.EmailAddress, 150);

        var region = Field(nameof(form.ResRegion), form.ResRegion, 150);
        var houseNo = Field(nameof(form.ResHouseNo), form.ResHouseNo, 100);
        var street = Field(nameof(form.ResStreet), form.ResStreet, 150);
        var subdivision = Field(nameof(form.ResSubdivision), form.ResSubdivision, 150);
        var barangay = Field(nameof(form.ResBarangay), form.ResBarangay, 150);
        var city = Field(nameof(form.ResCity), form.ResCity, 150);
        var province = Field(nameof(form.ResProvince), form.ResProvince, 150);
        var zipcode = Field(nameof(form.ResZipcode), form.ResZipcode, 10);

        bool Ok(string field) => errors.All(e => e.Field != $"Contact.{field}");
        email = ValidateContact(email, mobile, f => $"Contact.{f}", Ok, errors);

        if (zipcode is not null && !zipcode.All(char.IsAsciiDigit))
        {
            errors.Add(new FieldError($"Contact.{nameof(form.ResZipcode)}", "The ZIP code is digits only."));
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        row.TelephoneNo = telephone;
        row.MobileNo = mobile;
        row.EmailAddress = email;
        row.ResRegion = region;
        row.ResHouseNo = houseNo;
        row.ResStreet = street;
        row.ResSubdivision = subdivision;
        row.ResBarangay = barangay;
        row.ResCity = city;
        row.ResProvince = province;
        row.ResZipcode = zipcode;

        await db.SaveChangesAsync(ct);

        // These fields feed the PDS completeness checklist, so the badge has to be recomputed.
        await RecomputeStatusAsync(userId, ct);
        return ServiceResult.Ok("Contact details saved.");
    }

    // ------------------------------------------------------------------ Section II

    public async Task<ServiceResult> SaveFamilyAsync(int userId,
        IReadOnlyDictionary<string, string?> spouse,
        IReadOnlyDictionary<string, string?> father,
        IReadOnlyDictionary<string, string?> mother,
        IReadOnlyList<IReadOnlyDictionary<string, string?>> children,
        CancellationToken ct = default)
    {
        if (!await IsEmployeeAsync(userId, ct))
        {
            return ServiceResult.Fail("Your employee account was not found.");
        }

        var errors = new List<FieldError>();
        var spouseRow = Person<PdsSpouse>(PdsSchema.SpouseGroup, spouse, "spouse", errors);
        var fatherRow = Person<PdsFather>(PdsSchema.FatherGroup, father, "father", errors);
        var motherRow = Person<PdsMother>(PdsSchema.MotherGroup, mother, "mother", errors);
        var childRows = BuildRows<PdsChild>(PdsSchema.Children, children, errors);

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await UpsertSingleAsync(db.PdsSpouses, userId, spouseRow, Names(PdsSchema.SpouseGroup.Fields), ct);
        await UpsertSingleAsync(db.PdsFathers, userId, fatherRow, Names(PdsSchema.FatherGroup.Fields), ct);
        await UpsertSingleAsync(db.PdsMothers, userId, motherRow, Names(PdsSchema.MotherGroup.Fields), ct);
        await SyncRowsAsync(db.PdsChildren, userId, childRows, Names(PdsSchema.Children.Fields), ct);
        await db.SaveChangesAsync(ct);
        await RecomputeStatusAsync(userId, ct);
        await tx.CommitAsync(ct);
        return ServiceResult.Ok("Family background saved.");
    }

    /// <summary>A blank person block means "none" (row removed); a filled one needs at least surname and first name.</summary>
    private static T? Person<T>(PdsGroup group, IReadOnlyDictionary<string, string?> values, string who, List<FieldError> errors)
        where T : UserOwnedEntity, new()
    {
        if (PdsBinder.IsBlank(values, group.Fields))
        {
            return null;
        }

        var row = new T();
        PdsBinder.Apply(row, group.Fields, values, group.Prefix, errors);
        foreach (var name in new[] { "Surname", "FirstName" })
        {
            var key = $"{group.Prefix}[{name}]";
            if (string.IsNullOrEmpty(PdsBinder.Prop(typeof(T), name)!.GetValue(row) as string) && errors.All(e => e.Field != key))
            {
                var label = name == "Surname" ? "surname" : "first name";
                errors.Add(new FieldError(key, $"Give the {who}'s {label}, or clear the {who} fields."));
            }
        }

        return row;
    }

    // ------------------------------------------------------------------ Sections III–VIII and 41

    public async Task<ServiceResult> SaveListAsync(int userId, string listKey, IReadOnlyList<IReadOnlyDictionary<string, string?>> rows, CancellationToken ct = default)
    {
        var section = PdsSchema.List(listKey);
        if (section is null)
        {
            return ServiceResult.Fail("Unknown PDS section.");
        }

        if (!await IsEmployeeAsync(userId, ct))
        {
            return ServiceResult.Fail("Your employee account was not found.");
        }

        var errors = new List<FieldError>();
        var names = Names(section.Fields);
        string message = $"{section.Title} saved.";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        switch (listKey)
        {
            case "education":
                {
                    var built = BuildRows<PdsEducation>(section, rows, errors, (row, posted, _) =>
                        row.SchoolId = int.TryParse(posted.GetValueOrDefault("SchoolId"), out var id) && id > 0 ? id : null);
                    var schoolIds = built.Where(b => b.Row.SchoolId is not null).Select(b => b.Row.SchoolId!.Value).Distinct().ToList();
                    if (schoolIds.Count > 0)
                    {
                        var known = (await db.Schools.AsNoTracking().Where(s => schoolIds.Contains(s.Id)).Select(s => s.Id).ToListAsync(ct)).ToHashSet();
                        foreach (var (_, row) in built.Where(b => b.Row.SchoolId is int id && !known.Contains(id)))
                        {
                            row.SchoolId = null;
                        }
                    }

                    if (errors.Count == 0) await SyncRowsAsync(db.PdsEducation, userId, built, [.. names, nameof(PdsEducation.SchoolId)], ct);
                    break;
                }
            case "eligibility":
                {
                    var built = BuildRows<PdsEligibility>(section, rows, errors, (row, _, key) =>
                    {
                        if (row.DateOfExamination > clock.Today)
                            errors.Add(new FieldError($"{key}[DateOfExamination]", "Date of examination cannot be in the future."));
                    });
                    if (errors.Count == 0) await SyncRowsAsync(db.PdsEligibility, userId, built, names, ct);
                    break;
                }
            case "work":
                {
                    var built = BuildRows<PdsWorkExperience>(section, rows, errors);
                    if (errors.Count == 0) await SyncRowsAsync(db.PdsWorkExperience, userId, built, names, ct);
                    break;
                }
            case "voluntary":
                {
                    var built = BuildRows<PdsVoluntaryWork>(section, rows, errors);
                    if (errors.Count == 0) await SyncRowsAsync(db.PdsVoluntaryWork, userId, built, names, ct);
                    break;
                }
            case "training":
                {
                    // Rows are updated in place, so uploaded certificates (ProofOfCompletion/Invitation) are kept.
                    var built = BuildRows<PdsLearningDevelopment>(section, rows, errors);
                    if (errors.Count == 0) await SyncRowsAsync(db.PdsLearningDevelopment, userId, built, names, ct);
                    break;
                }
            case "other":
                {
                    var built = BuildRows<PdsOtherInformation>(section, rows, errors);
                    if (errors.Count == 0) await SyncRowsAsync(db.PdsOtherInformation, userId, built, names, ct);
                    break;
                }
            case "references":
                {
                    var built = BuildRows<PdsReference>(section, rows, errors);
                    if (errors.Count == 0)
                    {
                        await SyncRowsAsync(db.PdsReferences, userId, built, names, ct);
                        message = built.Count == 3 ? "References saved." : $"References saved ({built.Count} of 3). CS Form 212 needs three.";
                    }

                    break;
                }
            default:
                return ServiceResult.Fail("Unknown PDS section.");
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors); // the transaction rolls back on dispose; nothing was saved
        }

        await db.SaveChangesAsync(ct);
        await RecomputeStatusAsync(userId, ct);
        await tx.CommitAsync(ct);
        return ServiceResult.Ok(message);
    }

    /// <summary>
    /// Parses posted rows (blank rows skipped) into new, untracked entities. Each keeps the posted Id so
    /// <see cref="SyncRowsAsync{T}"/> can update the existing row in place. Error keys use the posted index.
    /// </summary>
    private List<(int? Id, T Row)> BuildRows<T>(
        PdsListSection section,
        IReadOnlyList<IReadOnlyDictionary<string, string?>> posted,
        List<FieldError> errors,
        Action<T, IReadOnlyDictionary<string, string?>, string>? extra = null)
        where T : UserOwnedEntity, new()
    {
        var result = new List<(int? Id, T Row)>();
        var dateFrom = PdsBinder.Prop(typeof(T), "DateFrom");
        var dateTo = PdsBinder.Prop(typeof(T), "DateTo");
        var birth = PdsBinder.Prop(typeof(T), "DateOfBirth");

        for (var i = 0; i < posted.Count; i++)
        {
            var values = posted[i];
            if (PdsBinder.IsBlank(values, section.Fields))
            {
                continue;
            }

            var key = $"{section.Prefix}[{i}]";
            var row = new T();
            var before = errors.Count;
            PdsBinder.Apply(row, section.Fields, values, key, errors);

            // Cross-field date rules, only for dates that parsed (a bad date already has its own error).
            bool Parsed(string field) => !errors.Skip(before).Any(e => e.Field == $"{key}[{field}]")
                && !string.IsNullOrWhiteSpace(values.GetValueOrDefault(field));
            var from = Parsed("DateFrom") ? dateFrom?.GetValue(row) as DateOnly? : null;
            var to = Parsed("DateTo") ? dateTo?.GetValue(row) as DateOnly? : null;
            if (from is DateOnly f && f > clock.Today)
                errors.Add(new FieldError($"{key}[DateFrom]", "“From” date cannot be in the future."));
            if (from is DateOnly f2 && to is DateOnly t && t < f2)
                errors.Add(new FieldError($"{key}[DateTo]", "“To” date cannot be before the “From” date."));
            if (Parsed("DateOfBirth") && birth?.GetValue(row) is DateOnly b && b > clock.Today)
                errors.Add(new FieldError($"{key}[DateOfBirth]", "Date of birth cannot be in the future."));

            extra?.Invoke(row, values, key);

            int? id = int.TryParse(values.GetValueOrDefault("Id"), out var parsed) && parsed > 0 ? parsed : null;
            result.Add((id, row));
        }

        var max = section.FixedRows ?? section.MaxRows;
        if (result.Count > max)
        {
            errors.Add(new FieldError(string.Empty, section.FixedRows is int n
                ? $"Give at most {n} {section.RowLabel.ToLowerInvariant()}s."
                : $"{section.Title} can have at most {max} entries."));
        }

        return result;
    }

    /// <summary>
    /// Makes the user's rows match <paramref name="rows"/>: posted ids that belong to this user are updated
    /// in place, the rest are inserted, and the user's rows that were not posted are deleted.
    /// Ids from someone else's rows never match (they are inserted as new rows for this user).
    /// </summary>
    private static async Task SyncRowsAsync<T>(DbSet<T> set, int userId, List<(int? Id, T Row)> rows, IReadOnlyCollection<string> properties, CancellationToken ct)
        where T : UserOwnedEntity
    {
        var existing = await set.Where(x => x.UserId == userId).ToListAsync(ct);
        var byId = existing.ToDictionary(x => x.Id);
        var kept = new HashSet<int>();

        foreach (var (id, row) in rows)
        {
            if (id is int i && byId.TryGetValue(i, out var current) && kept.Add(i))
            {
                PdsBinder.Copy(row, current, properties);
            }
            else
            {
                row.Id = 0;
                row.UserId = userId;
                set.Add(row);
            }
        }

        foreach (var stale in existing.Where(x => !kept.Contains(x.Id)))
        {
            set.Remove(stale);
        }
    }

    private static async Task UpsertSingleAsync<T>(DbSet<T> set, int userId, T? values, IReadOnlyCollection<string> properties, CancellationToken ct)
        where T : UserOwnedEntity
    {
        var row = await set.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (values is null)
        {
            if (row is not null) set.Remove(row);
            return;
        }

        if (row is null)
        {
            values.UserId = userId;
            set.Add(values);
        }
        else
        {
            PdsBinder.Copy(values, row, properties);
        }
    }

    // ------------------------------------------------------------------ Questions 34–40

    public async Task<ServiceResult> SaveQuestionsAsync(int userId, IReadOnlyDictionary<string, string?> answers, CancellationToken ct = default)
    {
        if (!await IsEmployeeAsync(userId, ct))
        {
            return ServiceResult.Fail("Your employee account was not found.");
        }

        var errors = new List<FieldError>();
        var input = new PdsQuestionnaire();

        foreach (var q in PdsSchema.Questions)
        {
            var answer = answers.GetValueOrDefault(q.Field);
            if (answer is "true" or "false")
                PdsBinder.Prop(typeof(PdsQuestionnaire), q.Field)!.SetValue(input, answer == "true");
            else
                errors.Add(new FieldError($"Questions[{q.Field}]", $"Answer question {q.Number} (Yes or No)."));
        }

        foreach (var q in PdsSchema.Questions.Where(q => q.DetailsField is not null))
        {
            var when = q.DetailsWhen ?? [q.Field];
            var number = when.Count > 1 ? q.Number.TrimEnd('a', 'b', 'c') : q.Number;
            var fields = new List<PdsField>
            {
                new(q.DetailsField!, $"Details for question {number}") { Required = true, MaxLength = q.DetailsMaxLength },
            };
            fields.AddRange(q.Extra);

            if (when.Any(f => answers.GetValueOrDefault(f) == "true"))
            {
                PdsBinder.Apply(input, fields, answers, "Questions", errors);
                if (input.Q35BDateFiled > clock.Today)
                    errors.Add(new FieldError("Questions[Q35BDateFiled]", "Date filed cannot be in the future."));
            }
            else
            {
                // Answered NO: any leftover details are dropped.
                foreach (var f in fields) PdsBinder.Prop(typeof(PdsQuestionnaire), f.Name)!.SetValue(input, null);
            }
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        var properties = PdsSchema.Questions
            .SelectMany(q => new[] { q.Field, q.DetailsField }.Concat(q.Extra.Select(e => e.Name)))
            .OfType<string>()
            .ToList();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await UpsertSingleAsync(db.PdsQuestionnaire, userId, input, properties, ct);
        await db.SaveChangesAsync(ct);
        await RecomputeStatusAsync(userId, ct);
        await tx.CommitAsync(ct);
        return ServiceResult.Ok("Answers to questions 34–40 saved.");
    }

    // ------------------------------------------------------------------ Page 4

    public async Task<ServiceResult> SavePage4Async(int userId, IReadOnlyDictionary<string, string?> values,
        IReadOnlyDictionary<string, IFormFile?> images, CancellationToken ct = default)
    {
        if (!await IsEmployeeAsync(userId, ct))
        {
            return ServiceResult.Fail("Your employee account was not found.");
        }

        var errors = new List<FieldError>();
        var input = new PdsPage4Details();

        // Page 4 can be saved a piece at a time; completeness is shown on the checklist instead.
        PdsBinder.Apply(input, PdsSchema.Page4Group.Fields, values, "Page4", errors, enforceRequired: false);
        if (input.DateAccomplished > clock.Today)
            errors.Add(new FieldError("Page4[DateAccomplished]", "Date accomplished cannot be in the future."));

        var uploads = new Dictionary<string, byte[]>();
        foreach (var (kind, field, label, _) in PdsSchema.Images)
        {
            if (!images.TryGetValue(kind, out var file) || file is null || file.Length == 0)
            {
                continue;
            }

            if (file.Length > MaxImageBytes)
            {
                errors.Add(new FieldError(field, $"{label} must be 2 MB or smaller."));
                continue;
            }

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            var bytes = buffer.ToArray();
            if (ImageContentType(bytes) is null)
            {
                errors.Add(new FieldError(field, $"{label} must be a JPG or PNG image."));
                continue;
            }

            uploads[kind] = bytes;
        }

        if (errors.Count > 0)
        {
            if (uploads.Count > 0 || images.Values.Any(f => f is { Length: > 0 }))
                errors.Add(new FieldError(string.Empty, "Nothing was saved. Choose your image files again after fixing the errors."));
            return ServiceResult.Fail(errors);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await db.PdsPage4Details.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (row is null)
        {
            row = new PdsPage4Details { UserId = userId };
            db.PdsPage4Details.Add(row);
        }

        PdsBinder.Copy(input, row, Names(PdsSchema.Page4Group.Fields));
        if (uploads.TryGetValue("photo", out var photo)) row.PassportPhoto = photo;
        if (uploads.TryGetValue("thumbmark", out var thumb)) row.RightThumbmark = thumb;
        if (uploads.TryGetValue("signature", out var signature)) row.ESignature = signature;

        await db.SaveChangesAsync(ct);
        await RecomputeStatusAsync(userId, ct);
        await tx.CommitAsync(ct);
        return ServiceResult.Ok(uploads.Count > 0 ? $"Page 4 saved with {uploads.Count} new image{(uploads.Count == 1 ? "" : "s")}." : "Page 4 saved.");
    }

    public async Task<(byte[] Bytes, string ContentType)?> GetImageAsync(int userId, string kind, CancellationToken ct = default)
    {
        var rows = db.PdsPage4Details.AsNoTracking().Where(x => x.UserId == userId);
        var bytes = kind switch
        {
            "photo" => await rows.Select(x => x.PassportPhoto).FirstOrDefaultAsync(ct),
            "thumbmark" => await rows.Select(x => x.RightThumbmark).FirstOrDefaultAsync(ct),
            "signature" => await rows.Select(x => x.ESignature).FirstOrDefaultAsync(ct),
            _ => null,
        };

        return bytes is not null && ImageContentType(bytes) is string type ? (bytes, type) : null;
    }

    /// <summary>Sniffs the file signature; the browser-supplied content type is never trusted.</summary>
    public static string? ImageContentType(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return "image/png";
        }

        return bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF ? "image/jpeg" : null;
    }

    // ------------------------------------------------------------------ helpers

    private Task<bool> IsEmployeeAsync(int userId, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.Id == userId && u.RoleId == RoleIds.Employee, ct);

    private static IReadOnlyCollection<string> Names(IEnumerable<PdsField> fields) => fields.Select(f => f.Name).ToList();

    /// <summary>Re-evaluates the whole PDS after a save and stores Draft/Complete on PdsPersonalInfo.Status.</summary>
    private async Task RecomputeStatusAsync(int userId, CancellationToken ct)
    {
        var data = await LoadAsync(userId, ct);
        if (data is null)
        {
            return;
        }

        var status = Evaluate(data).IsComplete ? PdsStatuses.Complete : PdsStatuses.Draft;
        var row = await db.PdsPersonalInfo.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (row is null)
        {
            // Accounts created before the PDS row existed: create it from the account names.
            db.PdsPersonalInfo.Add(new PdsPersonalInfo
            {
                UserId = userId,
                FirstName = data.FirstName,
                MiddleName = data.MiddleName,
                LastName = data.LastName,
                NameExtension = data.Suffix,
                Status = PdsStatuses.Draft,
            });
        }
        else if (row.Status != status)
        {
            logger.LogInformation("PDS of user {UserId} is now {Status}", userId, status);
            row.Status = status;
        }

        await db.SaveChangesAsync(ct);
    }
}