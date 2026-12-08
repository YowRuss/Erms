using System.Globalization;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Leave;

namespace Erms.Services.Cto;

/// <summary>
/// Fills HRDS-PAD Form No. 08 (Revised, January 2015) from a CtoApplication.
///
/// COORDINATE MAP - every field, by cell, on either "CTO" sheet. The two sheets differ only in the
/// approving signatory, so one map serves both.
///
///   FIELD                     CELL      HOW IT IS WRITTEN
///   Name of Employee          A2        label, then the name (merged A2:E2)
///   Position                  F2        label, then the position (merged F2:J2)
///   Office                    A3        label, then the office (merged A3:E3)
///   Date of Filing            F3        label, then the date (merged F3:J3)
///   Number of Day(s) applied  A5        heading, then the value on a second line (merged A5:E5)
///   Inclusive Date/s          F5        heading, then the value on a second line (merged F5:J5)
///   Recommender               F7        name then position, one per line (cell centred)
///   COC certification "as of" A10       label, then the date (merged A10:E10)
///   Number of Hours Earned    A11       label, then the hours (merged A11:E11)
///   Certifier                 A12       name then position, one per line (cell centred)
///   Approver                  F12       name then position, one per line (cell centred)
///   Approval                  L10       check box
///   Disapproval due to        L11       check box, with the reason appended to F10
///   LEDGER ROW 16
///     Beginning balance       A16       hours before this request (merged A16:B16)
///     Date of CTO             C16       the first day off
///     Used COCs               D16       hours spent (merged D16:F16)
///     Remaining COCs          G16       hours left after it (merged G16:H16)
///     Remarks                 J16       the purpose
///   "Approved by" block       D17       re-centred under the school's hand-set heading
///
/// The two check boxes are the template's own form controls, linked to the hidden helper column L
/// when the template was built, which is what SetCheckBox ticks. The signatories are ordinary cells
/// (unlike CS Form 6, which uses floating text boxes), so they are written with SetText.
/// </summary>
public sealed class CtoExporter(CtoOptions options, IWebHostEnvironment env)
{
    public const string SheetShort = "CTO; 5 days and below";
    public const string SheetLong = "CTO; beyond 5 days";

    /// <summary>Five days or less is signed off by the Attorney III; longer goes to the Assistant SDS.</summary>
    public const decimal ShortFormMaxDays = 5m;

    private static readonly string[] OtherSheets =
        ["Form 6; 5days and below", "Form 6; beyond 5 days", "Form 6; 5days and below (2)"];

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public byte[] Build(CtoApplication application, LeaveSubject subject, DateOnly asOf, OfficialFormTemplate template)
    {
        var path = Path.Combine(env.ContentRootPath, options.TemplatePath);
        var x = new XlsxTemplate(File.ReadAllBytes(path));
        var sheet = application.DaysApplied <= ShortFormMaxDays ? SheetShort : SheetLong;

        foreach (var name in OtherSheets.Concat([sheet == SheetShort ? SheetLong : SheetShort]))
        {
            x.HideSheet(name);
            x.RemovePrintArea(name);
        }

        x.ResetViews(sheet);

        // ---- who it is for
        Append(x, sheet, "A2", subject.FormalName);
        Append(x, sheet, "F2", subject.Position);
        Append(x, sheet, "A3", application.OfficeDepartment ?? subject.OfficeDepartment ?? options.OfficeDepartment);
        Append(x, sheet, "F3", application.DateOfFiling.ToString("MMMM d, yyyy", Inv));

        // ---- details of application: the value goes on a line of its own under the heading
        Below(x, sheet, "A5", $"{Num(application.DaysApplied)} day{(application.DaysApplied == 1m ? "" : "s")} " +
                              $"({Num(application.HoursUsed)} hours)");
        Below(x, sheet, "F5", application.InclusiveDates ?? LeaveService.InclusiveText(application.DateFrom, application.DateTo));

        // ---- certification of compensatory overtime credits
        Append(x, sheet, "A10", asOf.ToString("MMMM d, yyyy", Inv));
        Append(x, sheet, "A11", Num(application.BalanceBefore));

        // ---- approval
        var approved = application.Status == LeaveStatuses.Approved;
        var disapproved = application.Status == LeaveStatuses.Disapproved;
        x.SetCheckBox(sheet, "L10", approved);
        x.SetCheckBox(sheet, "L11", disapproved);

        if (disapproved && !string.IsNullOrWhiteSpace(application.HrRemarks))
        {
            x.SetText(sheet, "F10", string.Join(Environment.NewLine,
                LeaveExporter.Wrap(application.HrRemarks, 3, 40)));
        }

        // ---- the ledger line this availment adds
        x.SetText(sheet, "A16", Num(application.BalanceBefore));
        x.SetText(sheet, "C16", application.DateFrom.ToString("MMM d, yyyy", Inv));
        x.SetText(sheet, "D16", Num(application.HoursUsed));
        x.SetText(sheet, "G16", Num(approved ? application.BalanceAfter : application.BalanceBefore - application.HoursUsed));
        x.SetText(sheet, "J16", application.Purpose);

        // ---- signatories
        Signatories(x, sheet, template, application.DaysApplied <= ShortFormMaxDays);

        return x.Save();
    }

    // ------------------------------------------------------------------ signatories

    private static void Signatories(XlsxTemplate x, string sheet, OfficialFormTemplate t, bool shortForm)
    {
        // Centred cells, so the lines go in as they are.
        x.SetText(sheet, "F7", string.Join(Environment.NewLine,
            new[] { "", t.RecommenderName, t.RecommenderPosition }.Where(l => l is not null)));
        x.SetText(sheet, "A12", string.Join(Environment.NewLine,
            new[] { t.CertifierName, t.CertifierPosition }.Where(l => l is not null)));

        var block = Approver(t, shortForm);
        x.SetText(sheet, "F12", string.Join(Environment.NewLine, block));

        // "Approved by" is a left-aligned cell the school centred by hand, so the lines are padded to match.
        var heading = x.GetText(sheet, "D17") ?? "Approved by:";
        var width = heading.Replace("\r\n", "\n").Split('\n').Select(l => l.Length).DefaultIfEmpty(60).Max();
        x.SetText(sheet, "D17", string.Join(Environment.NewLine,
            new[] { "Approved by:", "" }.Concat(block.Select(l => l.PadLeft(l.Length + Math.Max(0, (width - l.Length) / 2))))));
    }

    private static string[] Approver(OfficialFormTemplate t, bool shortForm)
    {
        var name = shortForm ? t.ApproverShortName : t.ApproverLongName;
        var position = shortForm ? t.ApproverShortPosition : t.ApproverLongPosition;
        return [.. new[] { name }.Where(l => l is not null).Select(l => l!), .. FormTemplateService.Lines(position)];
    }

    // ------------------------------------------------------------------ writing beside / under a printed label

    /// <summary>"Name of Employee: " + the value, keeping the printed label.</summary>
    private static void Append(XlsxTemplate x, string sheet, string cell, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var label = (x.GetText(sheet, cell) ?? "").TrimEnd();
        x.SetText(sheet, cell, label.Length == 0 ? value : $"{label} {value}");
    }

    /// <summary>A heading that keeps its own line, with the value on the next one.</summary>
    private static void Below(XlsxTemplate x, string sheet, string cell, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var heading = (x.GetText(sheet, cell) ?? "").TrimEnd();
        x.SetText(sheet, cell, heading.Length == 0 ? value : $"{heading}{Environment.NewLine}{value}");
    }

    private static string Num(decimal value) => value.ToString("0.##", Inv);

    public static string FileName(LeaveSubject subject) =>
        $"CTO_Form_{Ascii($"{subject.Surname}_{subject.GivenName}")}.xlsx";

    /// <summary>Letters, digits and underscores only; spaces become underscores ("DELA CRUZ" -> "DELA_CRUZ").</summary>
    private static string Ascii(string value) =>
        string.Concat(value.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')).Trim('_')
            .Replace("__", "_").Replace("__", "_");
}