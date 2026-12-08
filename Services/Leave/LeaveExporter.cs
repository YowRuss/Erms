using System.Globalization;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;

namespace Erms.Services.Leave;

/// <summary>
/// Fills CS Form No. 6 (Revised 2020) from a LeaveApplication.
///
/// COORDINATE MAP - every field, by cell, on either "Form 6" sheet. The two sheets are identical
/// apart from the approving signatory, so one map serves both.
///
///   BOX                       CELL          HOW IT IS WRITTEN
///   1  Office/Department      B5            value (merged B5:D5)
///   2  Name (Last/First/Mid)  E5            one line, each part aligned under its label in E4
///   3  Date of filing         A6            the label's blank run is replaced
///   4  Position               E6 blank 1    the label's first blank run
///   5  Salary                 E6 blank 2    the label's second blank run
///   6.A Type of leave         N11..N35      check box, odd rows, one per type (LeaveTypes.Printed)
///       Others (write-in)     B41           the blank line under "Others:"
///   6.B Details of leave      O13,O15       Within the Philippines / Abroad
///                             O19,O21       In Hospital / Out Patient
///                             O33,O35       Master's Degree / BAR-Board review
///                             O39,O41       Monetization / Terminal leave
///       the "specify" text    I13/I15/I19/I21  the option's own blank line
///       women's illness       H27           the blank line under the women's heading
///   6.C Working days          B45 blank     the blank line
///       Inclusive dates       B48 blank     the blank line
///   6.D Commutation           O45,O47       Not Requested / Requested
///   7.A As of                 C53 blank     certification date
///       Total earned          D56,E56       vacation, sick
///       Less this application D57,E57
///       Balance               D58,E58
///   7.B Recommendation        O53,O55       For approval / For disapproval
///       reason                I55 blank, then I56..I59
///   7.C Approved for          C62,C63,C64   days with pay / without pay / others
///   7.D Disapproved due to    I62..I64      the reason again, where it was disapproved
///
/// The check boxes are the template's own form controls. Each was given a linked cell in a hidden
/// helper column (N and O) when the template was built, which is what SetCheckBox ticks.
///
/// The signatories under 7.A and 7.B are floating text boxes, not cells. Each is located by the
/// name the school typed into it (the Default* constants), then rewritten with the configured name.
/// </summary>
public sealed class LeaveExporter(LeaveOptions options, IWebHostEnvironment env)
{
    public const string SheetShort = "Form 6; 5days and below";
    public const string SheetLong = "Form 6; beyond 5 days";

    /// <summary>Applications of five working days or less are signed off by the principal; longer ones go higher.</summary>
    public const decimal ShortFormMaxDays = 5m;

    private static readonly string[] OtherSheets = ["CTO; 5 days and below", "CTO; beyond 5 days", "Form 6; 5days and below (2)"];
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public byte[] Build(LeaveApplication application, LeaveSubject subject, LeaveBalance balance, DateOnly asOf,
    OfficialFormTemplate template)
    {
        var path = Path.Combine(env.ContentRootPath, options.TemplatePath);
        var x = new XlsxTemplate(File.ReadAllBytes(path));
        var sheet = application.WorkingDays <= ShortFormMaxDays ? SheetShort : SheetLong;

        foreach (var name in OtherSheets.Concat([sheet == SheetShort ? SheetLong : SheetShort]))
        {
            x.HideSheet(name);
            x.RemovePrintArea(name);
        }

        x.ResetViews(sheet);

        Header(x, sheet, application, subject);
        TypeOfLeave(x, sheet, application);
        DetailsOfLeave(x, sheet, application);
        DaysAndDates(x, sheet, application);
        Certification(x, sheet, application, balance, asOf);
        Action(x, sheet, application);
        Signatories(x, sheet, template, application.WorkingDays <= ShortFormMaxDays);

        return x.Save();
    }

    // ------------------------------------------------------------------ boxes 1-5

    private static void Header(XlsxTemplate x, string sheet, LeaveApplication a, LeaveSubject s)
    {
        x.SetText(sheet, "B5", s.OfficeDepartment);

        // The three name parts sit under (Last) (First) (Middle), which are spaced inside the label in E4.
        // Reading the label and reusing its offsets keeps the parts aligned if the template is ever re-spaced.
        x.SetText(sheet, "E5", AlignUnder(x.GetText(sheet, "E4"), ["(Last)", "(First)", "(Middle)"],
            [s.Surname, s.GivenName, s.MiddleName ?? ""]));

        x.SetText(sheet, "A6", FillBlank(x.GetText(sheet, "A6"), 0, a.DateOfFiling.ToString("MMMM d, yyyy", Inv)));

        x.SetText(sheet, "E6", FillBlanks(x.GetText(sheet, "E6"),
            s.Position ?? "", a.Salary > 0m ? a.Salary.ToString("N2", Inv) : ""));
    }

    // ------------------------------------------------------------------ 6.A

    private static void TypeOfLeave(XlsxTemplate x, string sheet, LeaveApplication a)
    {
        foreach (var (type, row, _) in LeaveTypes.Printed)
        {
            x.SetCheckBox(sheet, $"N{row}", a.LeaveType == type);
        }

        if (a.LeaveType == LeaveTypes.Others && !string.IsNullOrWhiteSpace(a.LeaveTypeOthers))
        {
            x.SetText(sheet, "B41", FillBlank(x.GetText(sheet, "B41"), 0, a.LeaveTypeOthers!));
        }
    }

    // ------------------------------------------------------------------ 6.B

    private static void DetailsOfLeave(XlsxTemplate x, string sheet, LeaveApplication a)
    {
        foreach (var (detail, row, textCell, _) in LeaveDetails.Printed)
        {
            var chosen = a.LeaveDetails == detail;
            x.SetCheckBox(sheet, $"O{row}", chosen);

            if (chosen && textCell is not null && !string.IsNullOrWhiteSpace(a.LeaveDetailsSpecific))
            {
                x.SetText(sheet, textCell, FillBlank(x.GetText(sheet, textCell), 0, a.LeaveDetailsSpecific!));
            }
        }

        // Special Leave Benefits for Women has no check box of its own: only the illness line.
        if (a.LeaveType == LeaveTypes.WomenSpecial && !string.IsNullOrWhiteSpace(a.LeaveDetailsSpecific))
        {
            x.SetText(sheet, "H27", FillBlank(x.GetText(sheet, "H27"), 0, a.LeaveDetailsSpecific!));
        }
    }

    // ------------------------------------------------------------------ 6.C and 6.D

    private static void DaysAndDates(XlsxTemplate x, string sheet, LeaveApplication a)
    {
        x.SetText(sheet, "B45", FillBlank(x.GetText(sheet, "B45"), 0, Days(a.WorkingDays)));
        x.SetText(sheet, "B48", FillBlank(x.GetText(sheet, "B48"), 0,
            a.InclusiveDates ?? LeaveService.InclusiveText(a.DateFrom, a.DateTo)));

        x.SetCheckBox(sheet, "O45", a.Commutation == Commutations.NotRequested);
        x.SetCheckBox(sheet, "O47", a.Commutation == Commutations.Requested);
    }

    // ------------------------------------------------------------------ 7.A

    private static void Certification(XlsxTemplate x, string sheet, LeaveApplication a, LeaveBalance balance, DateOnly asOf)
    {
        x.SetText(sheet, "C53", FillBlank(x.GetText(sheet, "C53"), 0, asOf.ToString("MMMM d, yyyy", Inv)));

        var bucket = LeaveTypes.Bucket(a.LeaveType);

        // A disapproved application charges nothing, whatever was worked out when it was filed.
        var charged = a.Status == LeaveStatuses.Disapproved ? 0m : a.DaysWithPay;

        // Once it is approved the balance has already been debited, so the "total earned" line has to add it back.
        var settled = a.Status == LeaveStatuses.Approved;
        var vlEarned = balance.Vacation + (settled && bucket == LeaveBuckets.Vacation ? charged : 0m);
        var slEarned = balance.Sick + (settled && bucket == LeaveBuckets.Sick ? charged : 0m);
        var vlLess = bucket == LeaveBuckets.Vacation ? charged : 0m;
        var slLess = bucket == LeaveBuckets.Sick ? charged : 0m;

        x.SetText(sheet, "D56", Days(vlEarned));
        x.SetText(sheet, "E56", Days(slEarned));
        x.SetText(sheet, "D57", Days(vlLess));
        x.SetText(sheet, "E57", Days(slLess));
        x.SetText(sheet, "D58", Days(vlEarned - vlLess));
        x.SetText(sheet, "E58", Days(slEarned - slLess));
    }

    // ------------------------------------------------------------------ 7.B, 7.C, 7.D

    private static void Action(XlsxTemplate x, string sheet, LeaveApplication a)
    {
        var approved = a.Status == LeaveStatuses.Approved;
        var disapproved = a.Status == LeaveStatuses.Disapproved;

        x.SetCheckBox(sheet, "O53", approved);
        x.SetCheckBox(sheet, "O55", disapproved);

        // The reason runs across the blank on I55 and the four ruled lines under it.
        var reason = Wrap(disapproved ? a.HrRemarks : null, 5, 46);
        x.SetText(sheet, "I55", FillBlank(x.GetText(sheet, "I55"), 0, reason.ElementAtOrDefault(0) ?? ""));
        for (var i = 1; i < 5; i++)
        {
            x.SetText(sheet, $"I{55 + i}", FillBlank(x.GetText(sheet, $"I{55 + i}"), 0, reason.ElementAtOrDefault(i) ?? ""));
        }

        if (approved)
        {
            x.SetText(sheet, "C62", FillBlank(x.GetText(sheet, "C62"), 0, Days(a.DaysWithPay)));
            x.SetText(sheet, "C63", FillBlank(x.GetText(sheet, "C63"), 0, Days(a.DaysWithoutPay)));
        }

        // 7.D repeats the reason where the form prints it under "DISAPPROVED DUE TO".
        var tail = Wrap(disapproved ? a.HrRemarks : null, 3, 46);
        for (var i = 0; i < 3; i++)
        {
            x.SetText(sheet, $"I{62 + i}", FillBlank(x.GetText(sheet, $"I{62 + i}"), 0, tail.ElementAtOrDefault(i) ?? ""));
        }
    }

    // ------------------------------------------------------------------ signatories (7.A, 7.B)

    /// <summary>
    /// The names are floating text boxes, not cells, so each is found by the name currently in it. The
    /// positions under 7.A and 7.B are ordinary cells.
    /// </summary>
    private static void Signatories(XlsxTemplate x, string sheet, OfficialFormTemplate t, bool shortForm)
    {
        if (t.CertifierName is { } certifier)
        {
            x.SetDrawingText(sheet, DefaultCertifier, [certifier]);
        }

        if (t.RecommenderName is { } recommender)
        {
            x.SetDrawingText(sheet, DefaultRecommender, [recommender]);
        }

        x.SetText(sheet, "C60", t.CertifierPosition);
        x.SetText(sheet, "G60", t.RecommenderPosition);

        var name = shortForm ? t.ApproverShortName : t.ApproverLongName;
        var position = shortForm ? t.ApproverShortPosition : t.ApproverLongPosition;
        if (name is not null)
        {
            x.SetDrawingText(sheet, shortForm ? DefaultApproverShort : DefaultApproverLong,
                [name, .. FormTemplateService.Lines(position)]);
        }
    }

    // What the CNHS workbook has in each box, used only to find it.
    private const string DefaultCertifier = "RHEA MARIE A. ASUNCION";
    private const string DefaultRecommender = "EDUARDO C. DELA ROSA";
    private const string DefaultApproverShort = "ATTY. JEREMY JONES B. MARAMAG";
    private const string DefaultApproverLong = "JONATHAN A. FRONDA";

    // ------------------------------------------------------------------ writing onto a printed line

    /// <summary>Days without trailing zeros: 3, 0.5, 12.25.</summary>
    private static string Days(decimal value) => value.ToString("0.##", Inv);

    /// <summary>
    /// Fills every blank run on a printed line in one pass, right to left. Left to right would renumber
    /// them: once the first run is replaced it is no longer a run, so the second value lands nowhere.
    /// </summary>
    public static string? FillBlanks(string? label, params string[] values)
    {
        if (label is null)
        {
            return null;
        }

        var text = label;
        for (var i = values.Length - 1; i >= 0; i--)
        {
            text = FillBlank(text, i, values[i]);
        }

        return text;
    }

    /// <summary>
    /// Replaces the <paramref name="index"/>-th run of underscores in a printed label with the value,
    /// keeping the run's width so whatever follows on the line stays where the form puts it.
    /// </summary>
    public static string? FillBlank(string? label, int index, string value)
    {
        if (label is null)
        {
            return null;
        }

        var found = -1;
        for (var i = 0; i < label.Length;)
        {
            if (label[i] != '_')
            {
                i++;
                continue;
            }

            var start = i;
            while (i < label.Length && label[i] == '_')
            {
                i++;
            }

            if (++found != index)
            {
                continue;
            }

            var width = i - start;
            var text = value.Length >= width ? value : value.PadRight(width);
            return label[..start] + text + label[i..];
        }

        return label;
    }

    /// <summary>
    /// Lays values out at the character offsets their markers occupy in the label above, so each part
    /// prints under its own heading in a merged cell that cannot be split into columns.
    /// </summary>
    public static string AlignUnder(string? label, string[] markers, string[] values)
    {
        if (label is null)
        {
            return string.Join("   ", values.Where(v => !string.IsNullOrWhiteSpace(v)));
        }

        var line = new System.Text.StringBuilder();
        for (var i = 0; i < markers.Length && i < values.Length; i++)
        {
            var at = label.IndexOf(markers[i], StringComparison.Ordinal);
            if (at < 0)
            {
                at = line.Length + 3;
            }

            if (line.Length < at)
            {
                line.Append(' ', at - line.Length);
            }
            else if (line.Length > 0)
            {
                line.Append(' ');
            }

            line.Append(values[i]);
        }

        return line.ToString().TrimEnd();
    }

    /// <summary>Splits a reason into at most <paramref name="lines"/> ruled lines of about <paramref name="width"/> characters.</summary>
    public static IReadOnlyList<string> Wrap(string? text, int lines, int width)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>();
        var current = new System.Text.StringBuilder();

        foreach (var word in words)
        {
            if (current.Length > 0 && current.Length + 1 + word.Length > width)
            {
                result.Add(current.ToString());
                current.Clear();
                if (result.Count == lines)
                {
                    break;
                }
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(word);
        }

        if (current.Length > 0 && result.Count < lines)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    public static string FileName(LeaveSubject subject) =>
        $"CS_Form_6_{Ascii($"{subject.Surname}_{subject.GivenName}")}.xlsx";

    /// <summary>Letters, digits and underscores only; spaces become underscores ("DELA CRUZ" -> "DELA_CRUZ").</summary>
    private static string Ascii(string value) =>
        string.Concat(value.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')).Trim('_')
            .Replace("__", "_").Replace("__", "_");
}