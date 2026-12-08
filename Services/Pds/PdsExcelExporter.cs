using System.Globalization;
using System.Text;
using Erms.Data;
using Erms.Models.Entities;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Erms.Services.Pds;

public sealed class PdsExportOptions
{
    public const string Section = "Pds";

    /// <summary>The official CS Form No. 212 (Revised 2026) workbook, relative to the content root.</summary>
    public string TemplatePath { get; set; } = "Templates/CS_Form_No_212_Revised_2026_PDS.xlsx";
}

public sealed record PdsExportFile(byte[] Content, string FileName)
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

public interface IPdsExcelExporter
{
    /// <summary>Fills the official template. Fails (no exception) when the employee or the template is missing.</summary>
    Task<ServiceResult<PdsExportFile>> ExportAsync(int userId, CancellationToken ct = default);
}

/// <summary>
/// Writes an employee's PDS into the CSC CS Form No. 212 (Revised 2026) workbook: pages C1–C4, plus the
/// continuation sheets C5–C11 when a section has more rows than its page (unused ones are hidden).
/// Dates print dd/mm/yyyy and blanks print N/A, as the form instructs.
/// </summary>
public sealed class PdsExcelExporter(
    IPdsService pds,
    ErmsDbContext db,
    IWebHostEnvironment env,
    IOptions<PdsExportOptions> options,
    ILogger<PdsExcelExporter> logger) : IPdsExcelExporter
{
    private const string NA = "N/A";

    // Sheet names exactly as in the template.
    private const string C1 = "C1", C2 = "C2", C3 = "C3", C4 = "C4";
    private const string C5 = "C5_L&D cont.", C6 = "C6_Work Exp cont.", C7 = "C7_Family Background cont. ",
        C8 = "C8_Educ. Background cont.", C9 = "C9_Elig cont.", C10 = "C10_Vol. Work cont.", C11 = "C11_Other Info cont.";

    /// <summary>Where each continuation sheet signs: signature box and date cell.</summary>
    private static readonly Dictionary<string, (string SignatureBox, string PlaceholderCell, string DateCell)> Signatures = new()
    {
        [C1] = ("D61:I61", "D61", "L61"),
        [C2] = ("D43:H43", "D43", "J43"),
        [C3] = ("C47:F47", "C47", "I47"),
        [C5] = ("C50:E50", "C50", "H50"),
        [C6] = ("D40:F40", "D40", "I40"),
        [C7] = ("C24:F24", "C24", "I24"),
        [C8] = ("D43:I43", "D43", "L43"),
        [C9] = ("D29:F29", "D29", "I29"),
        [C10] = ("C35:F35", "C35", "I35"),
        [C11] = ("C35:E35", "C35", "H35"),
    };

    public async Task<ServiceResult<PdsExportFile>> ExportAsync(int userId, CancellationToken ct = default)
    {
        var data = await pds.LoadAsync(userId, ct);
        if (data is null)
        {
            return ServiceResult<PdsExportFile>.Fail("Employee not found.");
        }

        var path = Path.Combine(env.ContentRootPath, options.Value.TemplatePath);
        if (!File.Exists(path))
        {
            logger.LogError("PDS template not found at {Path}", path);
            return ServiceResult<PdsExportFile>.Fail($"The PDS template file is missing on the server ({options.Value.TemplatePath}).");
        }

        var x = new XlsxTemplate(await File.ReadAllBytesAsync(path, ct));
        var images = new Dictionary<string, byte[]>();
        foreach (var kind in new[] { "photo", "thumbmark", "signature" })
        {
            if (await pds.GetImageAsync(userId, kind, ct) is { } image) images[kind] = image.Bytes;
        }

        var used = new HashSet<string> { C1, C2, C3, C4 };
        var signedOn = Date(data.Page4?.DateAccomplished);

        WritePersonal(x, data);
        await WriteCitizenshipCountryAsync(x, data, ct);
        WriteFamily(x, data, used);
        WriteEducation(x, data, used);
        WriteEligibilityAndWork(x, data, used);
        WriteTrainingVoluntaryOther(x, data, used);
        WriteQuestions(x, data.Questions);
        WriteReferencesAndPage4(x, data, images);

        foreach (var sheet in Signatures.Keys)
        {
            if (!used.Contains(sheet))
            {
                x.HideSheet(sheet);
                continue;
            }

            var (box, placeholder, dateCell) = Signatures[sheet];
            if (images.TryGetValue("signature", out var signature))
            {
                x.SetText(sheet, placeholder, null);
                x.AddPicture(sheet, box, signature, "Signature");
            }

            x.SetText(sheet, dateCell, signedOn);
        }

        x.ResetViews(C1);
        var name = Ascii($"PDS_{data.LastName}_{data.FirstName}");
        logger.LogInformation("PDS of user {UserId} exported", userId);
        return ServiceResult<PdsExportFile>.Ok(new PdsExportFile(x.Save(), $"{name}.xlsx"));
    }

    // ------------------------------------------------------------------ C1: I. Personal information

    private static void WritePersonal(XlsxTemplate x, PdsData d)
    {
        var p = d.Personal;
        x.SetText(C1, "D10", Upper(d.LastName));
        x.SetText(C1, "D11", Upper(d.FirstName));
        x.SetText(C1, "N11", Upper(d.Suffix));
        x.SetText(C1, "D12", Upper(d.MiddleName));
        x.SetText(C1, "D13", ExportFormat.Date(p.DateOfBirth));
        x.SetText(C1, "D15", Text(p.PlaceOfBirth));

        x.SetCheckBox(C1, "D16", p.Sex == 1);
        x.SetCheckBox(C1, "E16", p.Sex == 0);

        x.SetCheckBox(C1, "D17", p.CivilStatus == "Single");
        x.SetCheckBox(C1, "E17", p.CivilStatus == "Married");
        x.SetCheckBox(C1, "D18", p.CivilStatus == "Widowed");
        x.SetCheckBox(C1, "E19", p.CivilStatus == "Separated");
        x.SetCheckBox(C1, "D20", p.CivilStatus == "Others");
        x.SetText(C1, "E20", p.CivilStatus == "Others" ? Text(p.CivilStatusOther) : null);

        x.SetCheckBox(C1, "J13", p.Citizenship == 1);
        x.SetCheckBox(C1, "K13", p.Citizenship == 2);
        x.SetCheckBox(C1, "L14", p.Citizenship == 2 && p.CitizenshipType == "By Birth");
        x.SetCheckBox(C1, "M14", p.Citizenship == 2 && p.CitizenshipType == "By Naturalization");

        x.SetText(C1, "D22", p.Height?.ToString("0.00", CultureInfo.InvariantCulture) ?? NA);
        x.SetText(C1, "D24", p.Weight?.ToString("0.##", CultureInfo.InvariantCulture) ?? NA);
        x.SetText(C1, "D25", Text(p.BloodType));
        x.SetText(C1, "D27", Text(p.UmidNo));
        x.SetText(C1, "D29", Text(p.PagibigNo));
        x.SetText(C1, "D31", Text(p.PhilhealthNo));
        x.SetText(C1, "D32", Text(p.PhilsysCardNo));
        x.SetText(C1, "D33", Text(p.TinNo));
        x.SetText(C1, "D34", Text(p.AgencyEmployeeNo));

        // 17. Residential and 18. Permanent address
        (string House, string Street, string Subdivision, string Barangay, string City, string Province, string Zip)[] blocks =
        [
            ("I17", "L17", "I19", "L19", "I22", "L22", "I24"),
            ("I25", "L25", "I27", "L27", "I29", "L29", "I31"),
        ];
        string?[][] values =
        [
            [p.ResHouseNo, p.ResStreet, p.ResSubdivision, p.ResBarangay, p.ResCity, p.ResProvince, p.ResZipcode],
            [p.PermHouseNo, p.PermStreet, p.PermSubdivision, p.PermBarangay, p.PermCity, p.PermProvince, p.PermZipcode],
        ];
        for (var i = 0; i < 2; i++)
        {
            var b = blocks[i];
            var v = values[i];
            string[] cells = [b.House, b.Street, b.Subdivision, b.Barangay, b.City, b.Province, b.Zip];
            for (var j = 0; j < cells.Length; j++) x.SetText(C1, cells[j], Text(v[j]));
        }

        x.SetText(C1, "I32", Text(p.TelephoneNo));
        x.SetText(C1, "I33", Text(p.MobileNo));
        x.SetText(C1, "I34", Text(p.EmailAddress));
    }

    /// <summary>
    /// The country drop-down (linked to J16) lists the template's countries in Q11:Q217. A name not on that
    /// list is written into its first entry (Q11) and selected, so the printed form still shows it.
    /// </summary>
    private async Task WriteCitizenshipCountryAsync(XlsxTemplate x, PdsData d, CancellationToken ct)
    {
        if (d.Personal.Citizenship != 2 || d.Personal.CountryId is not int countryId)
        {
            return; // keep the template's blank selection
        }

        var name = d.CountryName ?? await db.Countries.AsNoTracking().Where(c => c.Id == countryId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        if (name is null)
        {
            return;
        }

        var wanted = CountryKey(name);
        for (var row = 12; row <= 217; row++)
        {
            if (x.GetText(C1, $"Q{row}") is { } listed && CountryKey(listed) == wanted)
            {
                x.SetDropDown(C1, "J16", row - 10);
                return;
            }
        }

        x.SetText(C1, "Q11", name);
        x.SetDropDown(C1, "J16", 1);
    }

    private static readonly Dictionary<string, string> CountryAliases = new()
    {
        ["turkiye"] = "turkey",
        ["unitedstatesofamerica"] = "unitedstates",
        ["myanmar"] = "burma",
        ["czechia"] = "czechrepublic",
        ["eswatini"] = "swaziland",
        ["caboverde"] = "capeverde",
        ["northmacedonia"] = "macedonia",
        ["bahamas"] = "bahamasthe",
        ["gambia"] = "gambiathe",
        ["southkorea"] = "koreasouth",
        ["northkorea"] = "koreanorth",
        ["vaticancity"] = "holysee",
    };

    private static string CountryKey(string name)
    {
        var plain = new string(name.Normalize(NormalizationForm.FormD)
            .Where(ch => char.IsLetter(ch) && CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            .Select(char.ToLowerInvariant).ToArray());
        return CountryAliases.TryGetValue(plain, out var alias) ? alias : plain;
    }

    // ------------------------------------------------------------------ C1/C7: II. Family background

    private static void WriteFamily(XlsxTemplate x, PdsData d, HashSet<string> used)
    {
        var s = d.Spouse;
        x.SetText(C1, "D36", Upper(s?.Surname));
        x.SetText(C1, "D37", Upper(s?.FirstName));
        x.SetText(C1, "H37", Upper(s?.NameExtension));
        x.SetText(C1, "D38", Upper(s?.MiddleName));
        x.SetText(C1, "D39", Text(s?.Occupation));
        x.SetText(C1, "D40", Text(s?.EmployerBusinessName));
        x.SetText(C1, "D41", Text(s?.BusinessAddress));
        x.SetText(C1, "D42", Text(s?.TelephoneNo));

        x.SetText(C1, "D44", Upper(d.Father?.Surname));
        x.SetText(C1, "D45", Upper(d.Father?.FirstName));
        x.SetText(C1, "H45", Upper(d.Father?.NameExtension));
        x.SetText(C1, "D46", Upper(d.Father?.MiddleName));

        x.SetText(C1, "D48", Upper(d.Mother?.Surname));
        x.SetText(C1, "D49", Upper(d.Mother?.FirstName));
        x.SetText(C1, "D50", Upper(d.Mother?.MiddleName));

        // 23. Children: 13 lines on C1 (rows 37–49), the rest on C7 (rows 4–23).
        var children = d.Children.Select(c => new[] { Upper(c.ChildName), Date(c.DateOfBirth) }).ToList();
        Fill(x, children, used,
            new Block(C1, 37, 13, [("I", "I{0}:L{0}"), ("M", "M{0}:N{0}")]),
            new Block(C7, 4, 20, [("I", "I{0}:K{0}"), ("L", null)]));
    }

    // ------------------------------------------------------------------ C1/C8: III. Educational background

    private static readonly string[] Levels = ["Elementary", "Secondary", "Vocational / Trade Course", "College", "Graduate Studies"];

    private static void WriteEducation(XlsxTemplate x, PdsData d, HashSet<string> used)
    {
        var extra = new List<string[]>();
        for (var i = 0; i < Levels.Length; i++)
        {
            var row = 55 + i;
            var entries = d.Education.Where(e => e.Level == Levels[i]).ToList();
            if (entries.Count == 0)
            {
                x.SetText(C1, $"D{row}", NA);
                continue;
            }

            var first = EducationCells(entries[0]);
            string[] cols = ["D", "G", "J", "K", "L", "M", "N"];
            for (var c = 0; c < cols.Length; c++) x.SetText(C1, $"{cols[c]}{row}", first[c + 1]);
            extra.AddRange(entries.Skip(1).Select(EducationCells));
        }

        extra.AddRange(d.Education.Where(e => !Levels.Contains(e.Level)).Select(EducationCells));
        if (extra.Count > 0)
        {
            Fill(x, extra, used, new Block(C8, 6, 37,
                [("A", "A{0}:C{0}"), ("D", "D{0}:F{0}"), ("G", "G{0}:I{0}"), ("J", null), ("K", null), ("L", null), ("M", null), ("N", null)]));
        }

        static string[] EducationCells(PdsEducation e) =>
        [
            e.Level.ToUpperInvariant(), Text(e.SchoolName), Text(e.DegreeCourse), Text(e.PeriodFrom), Text(e.PeriodTo),
            Text(e.HighestLevelUnitsEarned), Text(e.YearGraduated), Text(e.ScholarshipAcademicHonors),
        ];
    }

    // ------------------------------------------------------------------ C2/C9/C6: IV. Eligibility, V. Work experience

    private static void WriteEligibilityAndWork(XlsxTemplate x, PdsData d, HashSet<string> used)
    {
        var eligibility = d.Eligibility.Select(e => new[]
        {
            Text(e.CareerService), Text(e.Rating), Date(e.DateOfExamination), Text(e.PlaceOfExamination), Text(e.LicenseNumber), Date(e.LicenseValidityDate),
        }).ToList();
        Fill(x, eligibility, used,
            new Block(C2, 5, 7, [("A", "A{0}:E{0}"), ("F", null), ("G", "G{0}:H{0}"), ("I", "I{0}:K{0}"), ("L", null), ("M", null)]),
            new Block(C9, 5, 24, [("A", "A{0}:E{0}"), ("F", null), ("G", "G{0}:H{0}"), ("I", null), ("J", null), ("K", null)]));

        var work = d.Work.Select(w => new[]
        {
            Date(w.DateFrom), w.DateTo is null ? "PRESENT" : Date(w.DateTo), Text(w.PositionTitle), Text(w.DepartmentAgencyOffice),
            ExportFormat.Money(w.MonthlySalary), Text(w.SalaryGradeStep), Text(w.StatusOfAppointment), w.GovtService ? "Y" : "N",
        }).ToList();
        (string, string?)[] workCols = [("A", "A{0}:B{0}"), ("C", null), ("D", "D{0}:F{0}"), ("G", "G{0}:I{0}"), ("J", null), ("K", null), ("L", null), ("M", null)];
        Fill(x, work, used, new Block(C2, 18, 24, workCols), new Block(C6, 7, 33, workCols));
    }

    // ------------------------------------------------------------------ C3/C5/C10/C11: VI. L&D, VII. Voluntary, VIII. Other

    private static void WriteTrainingVoluntaryOther(XlsxTemplate x, PdsData d, HashSet<string> used)
    {
        var training = d.Training.Select(t => new[]
        {
            Text(t.TitleOfLearningProgram), Date(t.DateFrom), Date(t.DateTo), Hours(t.NumberOfHours), Text(t.TypeOfLd), Text(t.ConductedSponsoredBy),
        }).ToList();
        (string, string?)[] trainingCols = [("A", "A{0}:D{0}"), ("E", null), ("F", null), ("G", null), ("H", null), ("I", "I{0}:K{0}")];
        Fill(x, training, used, new Block(C3, 5, 17, trainingCols), new Block(C5, 6, 44, trainingCols));

        var voluntary = d.Voluntary.Select(v => new[]
        {
            Text(v.OrganizationNameAddress), Date(v.DateFrom), Date(v.DateTo), Hours(v.NumberOfHours), Text(v.PositionNatureOfWork),
        }).ToList();
        (string, string?)[] voluntaryCols = [("A", "A{0}:D{0}"), ("E", null), ("F", null), ("G", null), ("H", "H{0}:K{0}")];
        Fill(x, voluntary, used, new Block(C3, 27, 9, voluntaryCols), new Block(C10, 6, 29, voluntaryCols));

        var other = d.Other.Select(o => new[] { Text(o.SpecialSkillsHobbies), Text(o.NonAcademicDistinctions), Text(o.MembershipInAssociation) }).ToList();
        (string, string?)[] otherCols = [("A", "A{0}:B{0}"), ("C", "C{0}:H{0}"), ("I", "I{0}:K{0}")];
        Fill(x, other, used, new Block(C3, 39, 7, otherCols), new Block(C11, 4, 31, otherCols));
    }

    // ------------------------------------------------------------------ C4: questions 34–40

    private static void WriteQuestions(XlsxTemplate x, PdsQuestionnaire? q)
    {
        void YesNo(string yesCell, string noCell, bool? answer)
        {
            x.SetCheckBox(C4, yesCell, answer == true);
            x.SetCheckBox(C4, noCell, answer == false);
        }

        YesNo("H3", "J3", q?.Q34A);
        YesNo("H8", "J8", q?.Q34B);
        if (q?.Q34A == true) x.SetText(C4, "H5", q.Q34Details);
        if (q?.Q34B == true) x.SetText(C4, "I11", q.Q34Details);

        YesNo("H13", "J13", q?.Q35A);
        x.SetText(C4, "I15", q?.Q35A == true ? q.Q35ADetails : null);

        YesNo("H18", "J18", q?.Q35B);
        x.SetText(C4, "L19", q?.Q35B == true ? q.Q35BDetails : null);
        x.SetText(C4, "L20", q?.Q35B == true ? Date(q.Q35BDateFiled) : null);
        x.SetText(C4, "L21", q?.Q35B == true ? q.Q35BCaseStatus : null);

        YesNo("H23", "J23", q?.Q36);
        x.SetText(C4, "I25", q?.Q36 == true ? q.Q36Details : null);
        YesNo("H27", "J27", q?.Q37);
        x.SetText(C4, "I29", q?.Q37 == true ? q.Q37Details : null);
        YesNo("H31", "J31", q?.Q38A);
        x.SetText(C4, "L32", q?.Q38A == true ? q.Q38ADetails : null);
        YesNo("H34", "J34", q?.Q38B);
        x.SetText(C4, "L35", q?.Q38B == true ? q.Q38BDetails : null);
        YesNo("H37", "J37", q?.Q39);
        x.SetText(C4, "I39", q?.Q39 == true ? q.Q39Details : null);

        YesNo("H43", "J43", q?.Q40A);
        x.SetText(C4, "M44", q?.Q40A == true ? q.Q40ADetails : null);
        YesNo("H45", "J45", q?.Q40B);
        x.SetText(C4, "M46", q?.Q40B == true ? q.Q40BDetails : null);
        YesNo("H47", "J47", q?.Q40C);
        x.SetText(C4, "M48", q?.Q40C == true ? q.Q40CDetails : null);
    }

    // ------------------------------------------------------------------ C4: 41 references, 42 declaration

    private static void WriteReferencesAndPage4(XlsxTemplate x, PdsData d, Dictionary<string, byte[]> images)
    {
        for (var i = 0; i < 3; i++)
        {
            var row = 52 + i;
            var r = i < d.References.Count ? d.References[i] : null;
            x.SetText(C4, $"A{row}", r is null ? (i == 0 ? NA : null) : Upper(r.Name));
            x.SetText(C4, $"G{row}", r is null ? null : Text(r.Address));
            x.SetText(C4, $"H{row}", r is null ? null : Text(r.TelephoneNo));
        }

        var p4 = d.Page4;
        x.SetText(C4, "D61", Text(p4?.GovIssuedId));
        x.SetText(C4, "D62", Text(p4?.IdLicensePassportNo));
        x.SetText(C4, "D64", Text(p4?.DatePlaceOfIssuance));
        x.SetText(C4, "G64", Date(p4?.DateAccomplished));

        if (images.TryGetValue("photo", out var photo)) x.AddPicture(C4, "K50:N55", photo, "Photo");
        if (images.TryGetValue("thumbmark", out var thumb)) x.AddPicture(C4, "L58:M64", thumb, "Right thumbmark");
        if (images.TryGetValue("signature", out var signature))
        {
            x.SetText(C4, "G60", null);
            x.AddPicture(C4, "G60:J62", signature, "Signature");
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>A run of rows on one sheet. Columns: start cell + optional merge pattern ("A{0}:D{0}").</summary>
    private sealed record Block(string Sheet, int FirstRow, int Rows, (string Col, string? Merge)[] Columns);

    /// <summary>Writes rows into the first block, then the continuation block(s). An empty list prints N/A once.</summary>
    private static void Fill(XlsxTemplate x, IReadOnlyList<string[]> rows, HashSet<string> used, params Block[] blocks)
    {
        if (rows.Count == 0)
        {
            var first = blocks[0];
            x.SetText(first.Sheet, $"{first.Columns[0].Col}{first.FirstRow}", NA);
            return;
        }

        var index = 0;
        foreach (var block in blocks)
        {
            for (var r = 0; r < block.Rows && index < rows.Count; r++, index++)
            {
                used.Add(block.Sheet);
                var row = block.FirstRow + r;
                for (var c = 0; c < block.Columns.Length; c++)
                {
                    var (col, merge) = block.Columns[c];
                    if (merge is not null) x.EnsureMerge(block.Sheet, string.Format(CultureInfo.InvariantCulture, merge, row));
                    x.SetText(block.Sheet, $"{col}{row}", rows[index][c]);
                }
            }
        }
    }

    private static string Text(string? value) => ExportFormat.Text(value);

    private static string Upper(string? value) => string.IsNullOrWhiteSpace(value) ? NA : value.Trim().ToUpperInvariant();

    private static string Date(DateOnly? value) => value is DateOnly d ? ExportFormat.Date(d) : NA;

    private static string Hours(decimal? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? NA;

    private static string Ascii(string value)
    {
        var plain = new string(value.Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
        return new string(plain.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray()).ToUpperInvariant();
    }
}