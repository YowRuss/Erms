using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Microsoft.Extensions.Options;
using static Erms.Services.Common.DocxTemplate;

namespace Erms.Services.Saln;

public sealed record SalnExportFile(byte[] Content, string FileName)
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
}

public interface ISalnWordExporter
{
    /// <summary>
    /// The SALN written into the 2025 SALN Form (Word). <paramref name="ownerId"/> limits it to that employee
    /// (null = any, for HR). Fails (no exception) when the SALN or the template is missing.
    /// </summary>
    Task<ServiceResult<SalnExportFile>> ExportAsync(int salnId, int? ownerId, CancellationToken ct = default);
}

/// <summary>
/// Fills the CSC 2025 SALN Form (Resolution No. 2500632): ticks the boxes, writes the names, the asset, liability,
/// business and relative tables (adding rows when there are more than the form has), the totals, the date and the
/// IDs. Signatures and the oath are left for the printed copy.
/// </summary>
public sealed class SalnWordExporter(
    ISalnService salns,
    IWebHostEnvironment env,
    IOptions<SalnOptions> options,
    ILogger<SalnWordExporter> logger) : ISalnWordExporter
{
    private const string NA = "N/A";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public async Task<ServiceResult<SalnExportFile>> ExportAsync(int salnId, int? ownerId, CancellationToken ct = default)
    {
        var saln = await salns.GetAsync(salnId, ownerId, ct);
        if (saln is null)
        {
            return ServiceResult<SalnExportFile>.Fail("SALN not found.");
        }

        var declarant = await salns.GetDeclarantAsync(saln.UserId, ct);
        if (declarant is null)
        {
            return ServiceResult<SalnExportFile>.Fail("Employee not found.");
        }

        var path = Path.Combine(env.ContentRootPath, options.Value.TemplatePath);
        if (!File.Exists(path))
        {
            logger.LogError("SALN template not found at {Path}", path);
            return ServiceResult<SalnExportFile>.Fail($"The SALN template file is missing on the server ({options.Value.TemplatePath}).");
        }

        var content = Fill(await File.ReadAllBytesAsync(path, ct), saln, declarant);
        return ServiceResult<SalnExportFile>.Ok(new SalnExportFile(content, FileName(saln, declarant)));
    }

    /// <summary>SALN_2025_DELA_CRUZ_JUAN.docx (annual) or SALN_EXIT_2026-03-31_DELA_CRUZ_JUAN.docx.</summary>
    public static string FileName(SalnInfo saln, SalnDeclarant declarant)
    {
        var when = saln.ComplianceType == SalnCompliance.Annual
            ? saln.AsOfDate.Year.ToString(Inv)
            : $"{saln.ComplianceType}_{saln.AsOfDate.ToString("yyyy-MM-dd", Inv)}";
        return Ascii($"SALN_{when}_{declarant.FamilyName}_{declarant.FirstName}") + ".docx";
    }

    public static string LongDate(DateOnly date) => date.ToString("MMMM d, yyyy", Inv);

    public static string Money(decimal value) => value.ToString("#,##0.00", Inv);

    /// <summary>Writes the SALN into the template bytes and returns the filled document.</summary>
    public static byte[] Fill(byte[] template, SalnInfo s, SalnDeclarant declarant)
    {
        var doc = new DocxTemplate(template);
        var totals = SalnTotals.Of(s);

        // ---- Compliance for: [ ] Assumption of office as of ___  [ ] Annual filing as of December 31, ___  [ ] Exit as of ___
        var compliance = doc.Paragraph("Assumption", "Annual filing");
        var (box, blank, value) = s.ComplianceType switch
        {
            SalnCompliance.Assumption => (0, 0, LongDate(s.AsOfDate)),
            SalnCompliance.Exit => (2, 2, LongDate(s.AsOfDate)),
            _ => (1, 1, s.AsOfDate.Year.ToString(Inv)),
        };
        Tick(compliance, box);
        FillBlank(compliance, value, occurrence: blank);

        // ---- Declarant and spouse
        var people = Rows(doc.Table("DECLARANT", "SPOUSE"));
        WritePerson(people, 0, declarant.FamilyName, NameWithSuffix(declarant.FirstName, declarant.Suffix), declarant.MiddleInitial,
            s.DeclarantPosition, s.DeclarantAgency, s.DeclarantAddress);
        WritePerson(people, 4, s.SpouseFamilyName, s.SpouseFirstName, s.SpouseMiddleInitial,
            s.SpousePosition, s.SpouseAgency, s.SpouseOfficeAddress);

        var filing = doc.Paragraph("Joint Filing", "Separate Filing");
        var filingBox = s.FilingType switch
        {
            SalnFilingTypes.Joint => 0,
            SalnFilingTypes.Separate => 1,
            SalnFilingTypes.NotApplicable => 2,
            _ => -1,
        };
        if (filingBox >= 0) Tick(filing, filingBox);

        // ---- Other spouses (multiple marriages): two lines on the form; extra names share the second line.
        var spouseLines = doc.Body.Elements(W + "p")
            .SkipWhile(p => !Text(p).Contains("MULTIPLE MARRIAGES", StringComparison.OrdinalIgnoreCase))
            .Skip(1)
            .TakeWhile(p => Text(p).Contains("___", StringComparison.Ordinal))
            .ToList();
        if (s.OtherSpouses is null)
        {
            if (spouseLines.Count > 0) Tick(spouseLines[0], 0);
        }
        else
        {
            var names = s.OtherSpouses.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < spouseLines.Count && i < names.Length; i++)
            {
                var text = i == spouseLines.Count - 1 ? string.Join(", ", names[i..]) : names[i];
                FillBlank(spouseLines[i], text, keepLine: BlankLine.End);
            }
        }

        // ---- Unmarried children below 18
        var childRows = Rows(doc.Table("NAME OF CHILD")).Where(r => Text(r).Contains("___", StringComparison.Ordinal)).ToList();
        var children = s.UnmarriedChildren;
        while (childRows.Count > 0 && childRows.Count < children.Count)
        {
            var copy = Copy(childRows[^1]);
            childRows[^1].AddAfterSelf(copy);
            childRows.Add(copy);
        }

        if (children.Count == 0 && childRows.Count > 0)
        {
            FillBlank(Cells(childRows[0])[0], NA, keepLine: BlankLine.Both);
            FillBlank(Cells(childRows[0])[1], NA, keepLine: BlankLine.Both);
        }

        for (var i = 0; i < children.Count && i < childRows.Count; i++)
        {
            var cells = Cells(childRows[i]);
            FillBlank(cells[0], children[i].Name, keepLine: BlankLine.Both);
            FillBlank(cells[1], SalnService.AgeOn(children[i].DateOfBirth, s.AsOfDate).ToString(Inv), keepLine: BlankLine.Both);
        }

        // ---- 1.a Real properties
        var real = Rows(doc.Table("EXACT", "LOCATION"));
        var realData = real.Skip(2).TakeWhile(r => !Text(r).Contains("Subtotal", StringComparison.OrdinalIgnoreCase)).ToList();
        if (s.RealProperties.Count > 0)
        {
            FillRows(realData, s.RealProperties, r => [r.Description, r.Kind, r.ExactLocation, Amount(r.AssessedValue),
                    Amount(r.CurrentFairMarketValue), r.AcquisitionYear, r.AcquisitionMode, Money(r.AcquisitionCost)],
                new Dictionary<int, string> { [0] = "left", [1] = "left", [2] = "left", [3] = "right", [4] = "right", [5] = "center", [6] = "left", [7] = "right" },
                size: 8);
        }
        else
        {
            FillRows(realData, new[] { NA }, _ => [NA], size: 8);
        }
        var realSubtotal = real.First(r => Text(r).Contains("Subtotal", StringComparison.OrdinalIgnoreCase));
        SetCell(Cells(realSubtotal)[^1], Money(totals.RealProperties), bold: true, align: "right", size: 9);

        // ---- 1.b Personal properties, subtotal and total assets
        var personal = Rows(doc.Table("DESCRIPTION", "ACQUISITION YEAR", "TOTAL ASSETS"));
        var personalData = personal.Skip(1).TakeWhile(r => !Text(r).Contains("Subtotal", StringComparison.OrdinalIgnoreCase)).ToList();
        if (s.PersonalProperties.Count > 0)
        {
            FillRows(personalData, s.PersonalProperties, p => [p.Description, p.YearAcquired, Money(p.AcquisitionCost)],
                new Dictionary<int, string> { [0] = "left", [1] = "center", [2] = "right" }, size: 9);
        }
        else
        {
            FillRows(personalData, new[] { NA }, _ => [NA], size: 9);
        }

        SetCell(Cells(personal.First(r => Text(r).Contains("Subtotal", StringComparison.OrdinalIgnoreCase)))[^1],
            Money(totals.PersonalProperties), bold: true, align: "right", size: 9);
        SetCell(Cells(personal.First(r => Text(r).Contains("TOTAL ASSETS", StringComparison.OrdinalIgnoreCase)))[^1],
            Money(totals.Assets), bold: true, align: "right", size: 9);

        // ---- 2. Liabilities, total and net worth
        var liabilities = Rows(doc.Table("NAME OF CREDITORS"));
        var liabilityData = liabilities.Skip(1).TakeWhile(r => !Text(r).Contains("TOTAL LIABILITIES", StringComparison.OrdinalIgnoreCase)).ToList();
        if (s.Liabilities.Count > 0)
        {
            FillRows(liabilityData, s.Liabilities, l => [l.Nature, l.NameOfCreditor, Money(l.OutstandingBalance)],
                new Dictionary<int, string> { [0] = "left", [1] = "left", [2] = "right" }, size: 9);
        }
        else
        {
            FillRows(liabilityData, new[] { NA }, _ => [NA], size: 9);
        }

        SetCell(Cells(liabilities.First(r => Text(r).Contains("TOTAL LIABILITIES", StringComparison.OrdinalIgnoreCase)))[^1],
            Money(totals.Liabilities), bold: true, align: "right", size: 9);
        SetCell(Cells(liabilities.First(r => Text(r).Contains("NET WORTH", StringComparison.OrdinalIgnoreCase)))[^1],
            Money(totals.NetWorth), bold: true, align: "right", size: 9);

        // ---- Business interests and financial connections
        if (!s.HasBusinessInterests)
        {
            Tick(doc.Paragraph("do not have any business interest"), 0);
        }
        else
        {
            var business = Rows(doc.Table("NAME OF ENTITY")).Skip(1).ToList();
            FillRows(business, s.BusinessInterests, b => [b.NameOfEntity, b.BusinessAddress, b.NatureOfBusinessInterest,
                b.DateOfAcquisition is { } d ? LongDate(d) : null], size: 8);
        }

        // ---- Relatives in the government service
        if (!s.HasRelativesGov)
        {
            Tick(doc.Paragraph("do not know of any relative"), 0);
        }
        else
        {
            var relatives = Rows(doc.Table("NAME OF RELATIVE")).Skip(1).ToList();
            FillRows(relatives, s.RelativesGov, r => [r.NameOfRelative, r.Relationship, r.Position, r.NameOfAgencyOfficeAddress], size: 8);
        }

        // ---- Date and government-issued IDs (the spouse's only for joint filing, where the spouse signs too)
        if (s.DateAccomplished is { } accomplished)
        {
            FillBlank(doc.Body.Elements(W + "p").First(p => Text(p).TrimStart().StartsWith("Date:", StringComparison.Ordinal)), LongDate(accomplished), keepLine: BlankLine.End);
        }

        var ids = Rows(doc.Table("Government Issued ID", "ID No."));
        var joint = s.FilingType == SalnFilingTypes.Joint;
        foreach (var (label, mine, spouse) in new[]
                 {
                     ("Government Issued ID", s.DeclarantIdType, s.SpouseIdType),
                     ("ID No.", s.DeclarantIdNo, s.SpouseIdNo),
                     ("Date Issued", s.DeclarantIdDateIssued, s.SpouseIdDateIssued),
                 })
        {
            var row = ids.FirstOrDefault(r => Text(Cells(r)[0]).Contains(label, StringComparison.OrdinalIgnoreCase));
            if (row is null) continue;
            var cells = Cells(row);
            if (cells.Count > 1) SetCell(cells[1], mine, bold: false, size: 8);
            if (joint && cells.Count > 4) SetCell(cells[4], spouse, bold: false, size: 8);
        }

        // ---- Footer: "Page n of ___" → total pages
        foreach (var footer in new[] { "word/footer1.xml", "word/footer2.xml", "word/footer3.xml" }.Where(doc.HasPart))
        {
            var root = doc.Part(footer).Root!;
            var t = root.Descendants(W + "t").FirstOrDefault(x => x.Value.Contains(" of ___", StringComparison.Ordinal));
            if (t is null) continue;
            var run = t.Parent!;
            t.Value = t.Value.Replace("___", "", StringComparison.Ordinal);
            t.SetAttributeValue(XNamespace.Xml + "space", "preserve");
            run.AddAfterSelf(Field("NUMPAGES", "2", run.Element(W + "rPr")));
        }

        return doc.Save();
    }

    private static void WritePerson(List<XElement> rows, int first, string? family, string? given, string? middleInitial,
        string? position, string? agency, string? address)
    {
        var names = Cells(rows[first]);
        SetCell(names[1], Upper(family));
        SetCell(names[2], Upper(given));
        SetCell(names[3], Upper(middleInitial));
        SetCell(names[^1], position);
        SetCell(Cells(rows[first + 1])[^1], agency);
        SetCell(Cells(rows[first + 2])[^1], address);
    }

    private static string? NameWithSuffix(string first, string? suffix) => suffix is null ? first : $"{first} {suffix}";

    private static string? Upper(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    private static string? Amount(decimal? value) => value is decimal d ? Money(d) : null;

    private static string Ascii(string value)
    {
        var plain = new string(value.Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
        var safe = new string(plain.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray()).ToUpperInvariant();
        while (safe.Contains("__", StringComparison.Ordinal)) safe = safe.Replace("__", "_", StringComparison.Ordinal);
        return safe.Trim('_');
    }
}