using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text;

namespace Erms.Services.Staff;

public interface IServiceRecordService
{
    /// <summary>The employee's service lines, oldest first, as the form shows them.</summary>
    Task<ServiceRecordForm?> GetFormAsync(int userId, CancellationToken ct = default);

    /// <summary>Name and birth details printed above the table.</summary>
    Task<ServiceRecordSubject?> GetSubjectAsync(int userId, CancellationToken ct = default);

    /// <summary>Replaces the employee's service lines with what was posted (HR only).</summary>
    Task<ServiceResult> SaveAsync(int userId, ServiceRecordForm form, CancellationToken ct = default);

    /// <summary>The plantilla positions offered in the Designation column.</summary>
    Task<IReadOnlyList<ServiceRecordPositionOption>> ListPositionsAsync(CancellationToken ct = default);

    Task<DateTime?> LastUpdatedAsync(int userId, CancellationToken ct = default);

    /// <summary>The printed wording; the stored row, or the built-in defaults the first time.</summary>
    Task<ServiceRecordTemplate> GetTemplateAsync(CancellationToken ct = default);

    Task<ServiceResult> SaveTemplateAsync(ServiceRecordTemplateForm form, int? editorId, CancellationToken ct = default);

    /// <summary>What the printed form still needs before it reads properly.</summary>
    IReadOnlyList<string> Missing(ServiceRecordSubject subject, ServiceRecordTemplate template, int rowCount);
}

public sealed class ServiceRecordService(ErmsDbContext db, IAppClock clock) : IServiceRecordService
{
    /// <summary>A long career is still well under this; the printed form stays one page per ~25 lines.</summary>
    public const int MaxRows = 80;

    /// <summary>The date a new account's PDS row starts with, before anyone has filled it in.</summary>
    private static readonly DateOnly PdsPlaceholderBirthDate = new(2000, 1, 1);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ reading

    public async Task<ServiceRecordForm?> GetFormAsync(int userId, CancellationToken ct = default)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId, ct))
        {
            return null;
        }

        var rows = await db.ServiceRecords.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.DateFrom).ThenBy(s => s.Id)
            .ToListAsync(ct);

        return new ServiceRecordForm
        {
            Rows = [.. rows.Select(r => new ServiceRecordRowForm
            {
                Id = r.Id,
                DateFrom = r.DateFrom.ToString("yyyy-MM-dd", Inv),
                DateTo = r.DateTo?.ToString("yyyy-MM-dd", Inv),
                PositionId = r.PositionId?.ToString(Inv),
                Designation = r.Designation,
                Status = r.Status,
                Salary = Amount(r.Salary),
                StationPlace = r.StationPlace,
                Branch = r.Branch,
                LeaveWithoutPay = r.LeaveWithoutPay,
                SeparationDate = r.SeparationDate?.ToString("yyyy-MM-dd", Inv),
                SeparationCause = r.SeparationCause,
                Remarks = r.Remarks,
            })],
        };
    }

    public async Task<ServiceRecordSubject?> GetSubjectAsync(int userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return null;
        }

        var pds = await db.PdsPersonalInfo.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        var placeOfBirth = NameText.Clean(pds?.PlaceOfBirth);

        // A new account starts with a placeholder date of birth. Printing it as fact on an official form would be
        // wrong, so it counts as unanswered until the PDS personal section has been filled in.
        var dateOfBirth = pds is null || (pds.DateOfBirth == PdsPlaceholderBirthDate && placeOfBirth is null)
            ? null
            : (DateOnly?)pds.DateOfBirth;

        return new ServiceRecordSubject(
            NameText.ToUpperNameOrEmpty(user.LastName),
            NameText.ToUpperNameOrEmpty(user.FirstName),
            Initial(user.MiddleName),
            NameText.Clean(user.Suffix),
            dateOfBirth,
            placeOfBirth);
    }

    public async Task<DateTime?> LastUpdatedAsync(int userId, CancellationToken ct = default) =>
        await db.ServiceRecords.AsNoTracking().Where(s => s.UserId == userId)
            .MaxAsync(s => (DateTime?)s.UpdatedAt, ct);

    public async Task<IReadOnlyList<ServiceRecordPositionOption>> ListPositionsAsync(CancellationToken ct = default) =>
        await db.Positions.AsNoTracking()
            .OrderBy(x => x.PositionName)
            .Select(x => new ServiceRecordPositionOption(x.Id, x.PositionName, x.PositionName + " (SG " + x.SalaryGrade + ")"))
            .ToListAsync(ct);

    // ------------------------------------------------------------------ saving

    public async Task<ServiceResult> SaveAsync(int userId, ServiceRecordForm form, CancellationToken ct = default)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId, ct))
        {
            return ServiceResult.Fail("Employee not found.");
        }

        var errors = new List<FieldError>();
        var parsed = new List<(int? Id, ServiceRecord Row)>();

        // Read once: every row checks its chosen position against this.
        var positions = (await db.Positions.AsNoTracking().ToListAsync(ct)).ToDictionary(x => x.Id, x => x.PositionName);

        for (var i = 0; i < form.Rows.Count; i++)
        {
            var r = form.Rows[i];
            if (Blank(r.DateFrom, r.DateTo, r.PositionId, r.Designation, r.Status, r.Salary, r.StationPlace,
                    r.Branch, r.LeaveWithoutPay, r.SeparationDate, r.SeparationCause, r.Remarks))
            {
                continue;
            }

            var key = $"Rows[{i}].";
            var from = ParseDate(r.DateFrom, key + "DateFrom", errors);
            if (from is null && NameText.Clean(r.DateFrom) is null)
            {
                errors.Add(new FieldError(key + "DateFrom", "Enter the date the appointment started."));
            }

            var to = ParseDate(r.DateTo, key + "DateTo", errors);
            if (from is { } f && to is { } t && t < f)
            {
                errors.Add(new FieldError(key + "DateTo", "The end date is before the start date."));
            }

            // A chosen position wins and its name is snapshotted; "Other" falls through to the typed title.
            int? positionId = null;
            string? designation;
            if (NameText.Clean(r.PositionId) is { } chosen)
            {
                if (!int.TryParse(chosen, NumberStyles.Integer, Inv, out var id) || !positions.TryGetValue(id, out var name))
                {
                    errors.Add(new FieldError(key + "PositionId", "That position is no longer on the list. Choose another, or Other."));
                    designation = null;
                }
                else
                {
                    positionId = id;
                    designation = name;
                }
            }
            else
            {
                designation = Text(r.Designation, 150, key + "Designation", errors);
                if (designation is null)
                {
                    errors.Add(new FieldError(key + "Designation", "Choose a position, or pick Other and type the designation."));
                }
            }

            var status = Text(r.Status, 50, key + "Status", errors);
            if (status is null)
            {
                errors.Add(new FieldError(key + "Status", "Enter the status (e.g. Perm, Temp, Casual)."));
            }

            var salary = Money(r.Salary, key + "Salary", errors);
            if (salary is null && NameText.Clean(r.Salary) is null)
            {
                errors.Add(new FieldError(key + "Salary", "Enter the salary."));
            }

            parsed.Add((r.Id, new ServiceRecord
            {
                UserId = userId,
                DateFrom = from ?? default,
                DateTo = to,
                PositionId = positionId,
                Designation = designation ?? "",
                Status = status ?? "",
                Salary = salary ?? 0m,
                StationPlace = Text(r.StationPlace, 255, key + "StationPlace", errors),
                Branch = Text(r.Branch, 50, key + "Branch", errors),
                LeaveWithoutPay = Text(r.LeaveWithoutPay, 50, key + "LeaveWithoutPay", errors),
                SeparationDate = ParseDate(r.SeparationDate, key + "SeparationDate", errors),
                SeparationCause = Text(r.SeparationCause, 255, key + "SeparationCause", errors),
                Remarks = Text(r.Remarks, 255, key + "Remarks", errors),
            }));
        }

        if (parsed.Count > MaxRows)
        {
            errors.Add(new FieldError("", $"A service record holds at most {MaxRows} lines."));
        }

        // Two lines may not cover the same day: the record has to read as one unbroken history.
        var byDate = parsed.Where(p => p.Row.DateFrom != default).OrderBy(p => p.Row.DateFrom).ToList();
        for (var i = 1; i < byDate.Count; i++)
        {
            var previous = byDate[i - 1].Row;
            var current = byDate[i].Row;
            if (previous.DateTo is null || previous.DateTo >= current.DateFrom)
            {
                var index = parsed.FindIndex(p => ReferenceEquals(p.Row, current));
                errors.Add(new FieldError($"Rows[{index}].DateFrom",
                    previous.DateTo is null
                        ? "An earlier line is still open (no end date), so this one cannot start."
                        : $"This overlaps the line ending {previous.DateTo:MMMM d, yyyy}."));
                break;
            }
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        var existing = await db.ServiceRecords.Where(s => s.UserId == userId).ToListAsync(ct);
        var byId = existing.ToDictionary(x => x.Id);
        var kept = new HashSet<int>();
        var now = clock.UtcNow;

        foreach (var (id, row) in parsed)
        {
            if (id is int key && byId.TryGetValue(key, out var target) && kept.Add(key))
            {
                Copy(row, target);
                target.UpdatedAt = now;
            }
            else
            {
                row.CreatedAt = now;
                row.UpdatedAt = now;
                db.ServiceRecords.Add(row);
            }
        }

        db.ServiceRecords.RemoveRange(existing.Where(x => !kept.Contains(x.Id)));
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok(parsed.Count == 0
            ? "Service record cleared."
            : $"Service record saved ({parsed.Count} {(parsed.Count == 1 ? "line" : "lines")}).");
    }

    private static void Copy(ServiceRecord from, ServiceRecord to)
    {
        to.DateFrom = from.DateFrom;
        to.DateTo = from.DateTo;
        to.PositionId = from.PositionId;
        to.Designation = from.Designation;
        to.Status = from.Status;
        to.Salary = from.Salary;
        to.StationPlace = from.StationPlace;
        to.Branch = from.Branch;
        to.LeaveWithoutPay = from.LeaveWithoutPay;
        to.SeparationDate = from.SeparationDate;
        to.SeparationCause = from.SeparationCause;
        to.Remarks = from.Remarks;
    }

    // ------------------------------------------------------------------ the printed wording

    public async Task<ServiceRecordTemplate> GetTemplateAsync(CancellationToken ct = default) =>
        await db.ServiceRecordTemplate.AsNoTracking().FirstOrDefaultAsync(t => t.Id == 1, ct) ?? Defaults();

    /// <summary>The wording of the DepEd form as supplied, used until HR saves its own.</summary>
    public static ServiceRecordTemplate Defaults() => new()
    {
        Id = 1,
        Line1 = "Republic of the Philippines",
        Line2 = "Department of Education",
        Title = "SERVICE RECORD",
        NameNote = "(If married woman, give also maiden name. Date herein\n"
            + "should be checked from birth or baptismal certificate or\n"
            + "some other reliable documents.)",
        CertificationText = "THIS  IS  TO  CERTIFY  that  the  employee  named  herein  above  actually  rendered  services  in  this  Office\n"
            + "as  shown  in  the  Service  Record  below  each  line  of  which  is  supported  by  appointments  and  other  papers  actually\n"
            + "issued  by  this  Office  and  approved  by  the  authorities  concerned.",
        IssuedText = "       Issued  in  compliance  with  Executive  Order No. 54  dated  August 10, 1954, and  in  accordance  with   Circular no. 58, dated  \n"
            + "August 10, 1954  of  the  system.",
        NothingFollows = "*** NOTHING FOLLOWS ***",
        CertifiedCorrect = "CERTIFIED CORRECT:",
        SealNote = "Not valid\nw/out seal",
        UseDitto = true,
    };

    public async Task<ServiceResult> SaveTemplateAsync(ServiceRecordTemplateForm form, int? editorId, CancellationToken ct = default)
    {
        var errors = new List<FieldError>();
        string? Line(string? value, int max, string field) => Text(value, max, field, errors);

        var line1 = Line(form.Line1, 150, nameof(form.Line1));
        var line2 = Line(form.Line2, 150, nameof(form.Line2));
        var title = Line(form.Title, 100, nameof(form.Title));
        if (line1 is null && line2 is null)
        {
            errors.Add(new FieldError(nameof(form.Line1), "Enter at least the first letterhead line."));
        }

        if (title is null)
        {
            errors.Add(new FieldError(nameof(form.Title), "Enter the title printed above the form."));
        }

        var template = await db.ServiceRecordTemplate.FirstOrDefaultAsync(t => t.Id == 1, ct);
        var nameNote = Lines(form.NameNote, 3, 500, nameof(form.NameNote), errors);
        var certification = Lines(form.CertificationText, 3, 1000, nameof(form.CertificationText), errors);
        var issued = Lines(form.IssuedText, 2, 1000, nameof(form.IssuedText), errors);
        var seal = Lines(form.SealNote, 2, 100, nameof(form.SealNote), errors);

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        if (template is null)
        {
            template = new ServiceRecordTemplate { Id = 1 };
            db.ServiceRecordTemplate.Add(template);
        }

        template.Line1 = line1 ?? "";
        template.Line2 = line2 ?? "";
        template.Line3 = Line(form.Line3, 150, nameof(form.Line3));
        template.Line4 = Line(form.Line4, 150, nameof(form.Line4));
        template.Line5 = Line(form.Line5, 150, nameof(form.Line5));
        template.Title = title ?? "SERVICE RECORD";
        template.NameNote = nameNote;
        template.CertificationText = certification;
        template.IssuedText = issued;
        template.NothingFollows = Line(form.NothingFollows, 100, nameof(form.NothingFollows)) ?? "";
        template.CertifiedCorrect = Line(form.CertifiedCorrect, 100, nameof(form.CertifiedCorrect)) ?? "";
        template.SealNote = seal;
        template.SignatoryName = NameText.ToUpperName(Line(form.SignatoryName, 150, nameof(form.SignatoryName)));
        template.SignatoryPosition = Line(form.SignatoryPosition, 150, nameof(form.SignatoryPosition));
        template.PreparedBy = Line(form.PreparedBy, 150, nameof(form.PreparedBy));
        template.UseDitto = form.UseDitto;
        template.UpdatedById = editorId;
        template.UpdatedAt = clock.UtcNow;

        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Service Record template saved. It is used by every Service Record from now on.");
    }

    public IReadOnlyList<string> Missing(ServiceRecordSubject subject, ServiceRecordTemplate template, int rowCount)
    {
        var missing = new List<string>();
        if (rowCount == 0) missing.Add("at least one service line");
        if (subject.DateOfBirth is null) missing.Add("date of birth (from the PDS)");
        if (NameText.Clean(subject.PlaceOfBirth) is null) missing.Add("place of birth (from the PDS)");
        if (NameText.Clean(template.SignatoryName) is null) missing.Add("a signatory on the template");
        return missing;
    }

    // ------------------------------------------------------------------ parsing helpers

    private static DateOnly? ParseDate(string? value, string field, List<FieldError> errors)
    {
        var text = NameText.Clean(value);
        if (text is null) return null;
        if (DateOnly.TryParseExact(text, ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "MM/dd/yyyy"], Inv, DateTimeStyles.None, out var date)
            && date.Year >= 1900)
        {
            return date;
        }

        errors.Add(new FieldError(field, "Enter a valid date."));
        return null;
    }

    private static decimal? Money(string? value, string field, List<FieldError> errors)
    {
        var text = NameText.Clean(value);
        if (text is null) return null;
        if (!CurrencyParser.TryParse(text, out var amount) || amount < 0 || amount >= 1_000_000_000m)
        {
            errors.Add(new FieldError(field, "Enter an amount like 42,594.00."));
            return null;
        }

        return decimal.Round(amount, 2);
    }

    private static string? Text(string? value, int max, string field, List<FieldError> errors)
    {
        var clean = NameText.Clean(value);
        if (clean is not null && clean.Length > max)
        {
            errors.Add(new FieldError(field, $"Use at most {max} characters."));
        }

        return clean;
    }

    /// <summary>
    /// A paragraph the form prints on fixed rows: at most <paramref name="maxLines"/> lines. Line breaks are kept
    /// (NameText.Clean would collapse them), so each line lands on the row of the form it belongs to.
    /// </summary>
    private static string? Lines(string? value, int maxLines, int max, string field, List<FieldError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var lines = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal)
            .Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        if (lines.Count > maxLines)
        {
            errors.Add(new FieldError(field, $"The form has room for {maxLines} lines here; this has {lines.Count}."));
        }

        var text = string.Join("\n", lines);
        if (text.Length > max)
        {
            errors.Add(new FieldError(field, $"Use at most {max} characters."));
        }

        return text.Length == 0 ? null : text.Normalize(NormalizationForm.FormC);
    }

    private static bool Blank(params string?[] values) => values.All(string.IsNullOrWhiteSpace);

    private static string? Initial(string? middleName) =>
        NameText.Clean(middleName) is { } m ? char.ToUpperInvariant(m[0]) + "." : null;

    private static string? Amount(decimal? value) => value?.ToString("#,##0.00", Inv);
}