using System.Globalization;
using System.Text;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Microsoft.Extensions.Options;

namespace Erms.Services.Staff;

public sealed class ServiceRecordOptions
{
    public const string Section = "ServiceRecord";

    /// <summary>The Service Record workbook, relative to the content root.</summary>
    public string TemplatePath { get; set; } = "Templates/Service_Record.xlsx";
}

public sealed record ServiceRecordFile(byte[] Content, string FileName)
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

public interface IServiceRecordExporter
{
    /// <summary>
    /// The employee's service record written into the Service Record form, with the wording HR saved.
    /// Fails (no exception) when the employee or the template file is missing.
    /// </summary>
    Task<ServiceResult<ServiceRecordFile>> ExportAsync(int userId, CancellationToken ct = default);

    /// <summary>A one-line sample, for checking the template wording without opening an employee.</summary>
    Task<ServiceResult<ServiceRecordFile>> ExportSampleAsync(CancellationToken ct = default);
}

/// <summary>
/// Fills the DepEd Service Record workbook: the letterhead and both certifications come from the template
/// HR edits in the system, the table grows a row per appointment, and a repeated value prints as "-do-"
/// the way the form is written by hand. Column J (hidden on the form) carries HR's own remarks.
/// </summary>
public sealed class ServiceRecordExporter(
    IServiceRecordService records,
    IWebHostEnvironment env,
    IOptions<ServiceRecordOptions> options,
    ILogger<ServiceRecordExporter> logger) : IServiceRecordExporter
{
    private const string Sheet = "Sheet1";
    public const string DittoLabel = "-do-";
    private const string Ditto = DittoLabel;

    // Where the form keeps each piece. The data table starts at FirstDataRow and grows downwards.
    private const int FirstHeaderRow = 4;      // A4:J4 .. A8:J8, the letterhead
    private const int TitleRow = 10;           // A10:I10
    private const int NameRow = 12;            // B12 name, F12..F14 the note beside it
    private const int BirthRow = 15;           // B15 date of birth, D15 place of birth
    private const int CertificationRow = 18;   // B18, then A19, A20
    private const int FirstDataRow = 25;

    /// <summary>The form's first data row is taller than the rest; the lines added below match the rest.</summary>
    private const double DataRowHeight = 18;

    /// <summary>A designation or station too long for its column wraps, and its line grows to hold both lines.</summary>
    private const double WrappedRowHeight = 33;
    private const int DesignationFits = 16;
    private const int StationFits = 33;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public async Task<ServiceResult<ServiceRecordFile>> ExportAsync(int userId, CancellationToken ct = default)
    {
        var subject = await records.GetSubjectAsync(userId, ct);
        var form = subject is null ? null : await records.GetFormAsync(userId, ct);
        if (subject is null || form is null)
        {
            return ServiceResult<ServiceRecordFile>.Fail("Employee not found.");
        }

        var template = await records.GetTemplateAsync(ct);
        return await BuildAsync(subject, form, template, FileName(subject), ct);
    }

    public async Task<ServiceResult<ServiceRecordFile>> ExportSampleAsync(CancellationToken ct = default)
    {
        var subject = new ServiceRecordSubject("DELA CRUZ", "JUAN", "P.", null, new DateOnly(1990, 6, 12), "Tuguegarao City");
        var form = new ServiceRecordForm
        {
            Rows =
            [
                new ServiceRecordRowForm
                {
                    DateFrom = "2019-06-03", DateTo = "2024-12-31", Designation = "Teacher I", Status = "Perm",
                    Salary = "324,000.00", StationPlace = "Cagayan National High School", Branch = "Nat'l.",
                    LeaveWithoutPay = "None", SeparationCause = "None", Remarks = "Original appointment",
                },
                new ServiceRecordRowForm
                {
                    DateFrom = "2025-01-01", Designation = "Teacher I", Status = "Perm",
                    Salary = "360,288.00", StationPlace = "Cagayan National High School", Branch = "Nat'l.",
                    LeaveWithoutPay = "None", SeparationCause = "None", Remarks = "NBC 589",
                },
            ],
        };

        return await BuildAsync(subject, form, await records.GetTemplateAsync(ct), "Service_Record_SAMPLE.xlsx", ct);
    }

    /// <summary>Service_Record_DELA_CRUZ_JUAN.xlsx</summary>
    public static string FileName(ServiceRecordSubject subject) =>
        $"Service_Record_{Ascii($"{subject.Surname}_{subject.GivenName}")}.xlsx";

    private async Task<ServiceResult<ServiceRecordFile>> BuildAsync(
        ServiceRecordSubject subject, ServiceRecordForm form, ServiceRecordTemplate template, string fileName, CancellationToken ct)
    {
        var path = Path.Combine(env.ContentRootPath, options.Value.TemplatePath);
        if (!File.Exists(path))
        {
            logger.LogError("Service Record template not found at {Path}", path);
            return ServiceResult<ServiceRecordFile>.Fail($"The Service Record template file is missing on the server ({options.Value.TemplatePath}).");
        }

        var x = new XlsxTemplate(await File.ReadAllBytesAsync(path, ct));
        Fill(x, subject, form, template);
        return ServiceResult<ServiceRecordFile>.Ok(new ServiceRecordFile(x.Save(), fileName));
    }

    /// <summary>Writes everything into the open workbook. Public so the shape of the form can be tested directly.</summary>
    public static void Fill(XlsxTemplate x, ServiceRecordSubject subject, ServiceRecordForm form, ServiceRecordTemplate template)
    {
        var rows = form.Rows;

        // ---- letterhead and title
        var head = new[] { template.Line1, template.Line2, template.Line3, template.Line4, template.Line5 };
        for (var i = 0; i < head.Length; i++)
        {
            x.SetText(Sheet, $"A{FirstHeaderRow + i}", head[i]);
        }

        x.SetText(Sheet, $"A{TitleRow}", template.Title);

        // ---- name, the note beside it, and birth
        x.SetText(Sheet, $"B{NameRow}", NameLine(subject));
        WriteLines(x, template.NameNote, "F", NameRow, 3);
        x.SetText(Sheet, $"B{BirthRow}", subject.DateOfBirth is { } born ? born.ToString("MMMM d, yyyy", Inv) : null);
        x.SetText(Sheet, $"D{BirthRow}", subject.PlaceOfBirth);

        // ---- "THIS IS TO CERTIFY ...": the first line is indented into B, the rest run from A
        var certification = Split(template.CertificationText, 3);
        x.SetText(Sheet, $"B{CertificationRow}", certification.ElementAtOrDefault(0));
        x.SetText(Sheet, $"A{CertificationRow + 1}", certification.ElementAtOrDefault(1));
        x.SetText(Sheet, $"A{CertificationRow + 2}", certification.ElementAtOrDefault(2));

        // ---- the table: one row per appointment, then everything below moves down with it
        var count = Math.Max(rows.Count, 1);
        x.InsertRowsBelow(Sheet, FirstDataRow, count - 1, DataRowHeight);

        string? Previous(int index, Func<ServiceRecordRowForm, string?> field) =>
            index == 0 ? null : field(rows[index - 1]);

        string? Repeat(int index, Func<ServiceRecordRowForm, string?> field)
        {
            var value = NameText.Clean(field(rows[index]));
            if (!template.UseDitto || value is null)
            {
                return value;
            }

            var before = NameText.Clean(Previous(index, field));
            return before is not null && string.Equals(before, value, StringComparison.OrdinalIgnoreCase) ? Ditto : value;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var line = FirstDataRow + i;

            if (Date(row.DateFrom) is { } from) x.SetDate(Sheet, $"A{line}", from);
            else x.SetText(Sheet, $"A{line}", NameText.Clean(row.DateFrom));

            if (Date(row.DateTo) is { } to) x.SetDate(Sheet, $"B{line}", to);
            else x.SetText(Sheet, $"B{line}", "Present");

            var designation = Repeat(i, r => r.Designation);
            var station = Repeat(i, r => r.StationPlace);
            x.SetText(Sheet, $"C{line}", designation);
            x.SetText(Sheet, $"D{line}", Repeat(i, r => r.Status));

            if (Number(row.Salary) is { } salary)
            {
                x.SetNumber(Sheet, $"E{line}", salary);
            }
            else
            {
                x.SetText(Sheet, $"E{line}", null);
            }

            x.SetText(Sheet, $"F{line}", station);
            x.SetText(Sheet, $"G{line}", Repeat(i, r => r.Branch));
            x.SetText(Sheet, $"H{line}", Repeat(i, r => r.LeaveWithoutPay));
            x.SetText(Sheet, $"I{line}", Repeat(i, Separation));
            x.SetText(Sheet, $"J{line}", NameText.Clean(row.Remarks));

            if ((designation?.Length ?? 0) > DesignationFits || (station?.Length ?? 0) > StationFits)
            {
                x.SetRowHeight(Sheet, line, WrappedRowHeight);
            }
        }

        // ---- everything under the table, now that its height is known
        var after = FirstDataRow + count;
        x.SetText(Sheet, $"A{after}", template.NothingFollows);
        x.SetText(Sheet, $"J{after}", null);

        var issued = Split(template.IssuedText, 2);
        x.SetText(Sheet, $"A{after + 1}", issued.ElementAtOrDefault(0));
        x.SetText(Sheet, $"A{after + 2}", issued.ElementAtOrDefault(1));

        x.SetText(Sheet, $"F{after + 4}", "                  " + template.CertifiedCorrect);
        WriteLines(x, template.SealNote, "B", after + 6, 2);
        x.SetText(Sheet, $"F{after + 7}", template.SignatoryName);
        x.SetText(Sheet, $"F{after + 8}", template.SignatoryPosition);

        x.SetFooter(Sheet, NameText.Clean(template.PreparedBy) is { } by ? $"Prepared by: {by}" : null, "Page &P of &N");
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>"DELA CRUZ, JUAN P." — the surname, given name and initial as the form's three captions read.</summary>
    private static string NameLine(ServiceRecordSubject subject)
    {
        var given = subject.Suffix is null ? subject.GivenName : $"{subject.GivenName} {subject.Suffix}";
        var parts = new[] { subject.Surname, given, subject.MiddleInitial }.Where(p => !string.IsNullOrWhiteSpace(p));
        return string.Join(", ", parts);
    }

    /// <summary>The separation column holds a date, a cause, or both.</summary>
    private static string? Separation(ServiceRecordRowForm row)
    {
        var cause = NameText.Clean(row.SeparationCause);
        return Date(row.SeparationDate) is { } date
            ? $"{date.ToString("MM/dd/yy", Inv)}{(cause is null ? "" : " " + cause)}"
            : cause;
    }

    private static void WriteLines(XlsxTemplate x, string? text, string column, int firstRow, int maxLines)
    {
        var lines = Split(text, maxLines);
        for (var i = 0; i < maxLines; i++)
        {
            x.SetText(Sheet, $"{column}{firstRow + i}", lines.ElementAtOrDefault(i));
        }
    }

    private static string[] Split(string? text, int maxLines) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : [.. text.Replace("\r", "", StringComparison.Ordinal).Split('\n').Take(maxLines)];

    private static DateOnly? Date(string? value) =>
        DateOnly.TryParseExact(NameText.Clean(value) ?? "", "yyyy-MM-dd", Inv, DateTimeStyles.None, out var date) ? date : null;

    private static decimal? Number(string? value) => CurrencyParser.TryParse(value, out var amount) ? amount : null;

    private static string Ascii(string value)
    {
        var plain = new string(value.Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
        var safe = new string(plain.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray()).ToUpperInvariant();
        while (safe.Contains("__", StringComparison.Ordinal)) safe = safe.Replace("__", "_", StringComparison.Ordinal);
        return safe.Trim('_');
    }
}