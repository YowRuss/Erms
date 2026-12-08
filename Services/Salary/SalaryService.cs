using System.Globalization;
using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.Salary;

/// <summary>
/// What an employee earned on a given date, and when their next step falls due.
/// Everything here is effective-dated: ask for a date, get the answer as it stood that day.
/// </summary>
public interface ISalaryService
{
    /// <summary>
    /// The employee's monthly salary on <paramref name="asOf"/>, or null when it cannot be worked out
    /// (no step history, no position, or no matrix covering that date). Never guesses.
    /// </summary>
    Task<SalarySnapshot?> GetSalaryAsync(int userId, DateOnly asOf, CancellationToken ct = default);

    /// <summary>Whether a step increment falls strictly inside the period, so the salary changes mid-leave.</summary>
    Task<bool> SpansIncrementAsync(int userId, DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>Everyone whose next step is due on or before <paramref name="asOf"/> and not yet granted.</summary>
    Task<IReadOnlyList<StepIncrementCandidate>> ListEligibleAsync(DateOnly asOf, CancellationToken ct = default);

    /// <summary>The employee's step changes, newest first, with the next due date worked out.</summary>
    Task<StepHistoryView?> GetHistoryAsync(int userId, CancellationToken ct = default);

    /// <summary>Records a step change. Also updates the quick current values on the user row.</summary>
    Task<ServiceResult> GrantStepAsync(StepGrantForm form, int grantedById, CancellationToken ct = default);

    Task<ServiceResult> DeleteStepAsync(int id, CancellationToken ct = default);

    Task<SalarySetting> GetSettingAsync(CancellationToken ct = default);
    Task<ServiceResult> SaveSettingAsync(int intervalMonths, int maxStep, CancellationToken ct = default);
}

/// <summary>One answer to "what did this employee earn on this date".</summary>
public sealed record SalarySnapshot(
    decimal Amount,
    int SalaryGrade,
    int Step,
    DateOnly AsOf,
    string MatrixName,
    DateOnly MatrixEffectiveFrom,
    DateOnly StepEffectiveFrom);

/// <summary>An employee whose next step has fallen due.</summary>
public sealed record StepIncrementCandidate(
    int UserId,
    string FullName,
    string? PositionName,
    int? SalaryGrade,
    int CurrentStep,
    int NextStep,
    DateOnly SinceDate,
    DateOnly DueOn,
    int MonthsOverdue,
    decimal? CurrentAmount,
    decimal? NextAmount);

/// <summary>The step history page for one employee.</summary>
public sealed record StepHistoryView(
    int UserId,
    string FullName,
    string? PositionName,
    int? SalaryGrade,
    IReadOnlyList<StepHistoryRow> Rows,
    DateOnly? NextDueOn,
    bool AtMaxStep,
    int IntervalMonths,
    int MaxStep);

public sealed record StepHistoryRow(
    int Id,
    int Step,
    DateOnly EffectiveFrom,
    string Reason,
    string? PositionName,
    string? Remarks,
    decimal? Amount,
    string? GrantedBy);

/// <summary>What the grant form posts. Strings, so a rejected value is echoed back as typed.</summary>
public sealed class StepGrantForm
{
    public int? Id { get; set; }
    public int UserId { get; set; }
    public string? Step { get; set; }
    public string? EffectiveFrom { get; set; }
    public string? Reason { get; set; }
    public string? Remarks { get; set; }
}

public sealed class SalaryService(ErmsDbContext db, IAppClock clock) : ISalaryService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public async Task<SalarySetting> GetSettingAsync(CancellationToken ct = default)
    {
        var row = await db.SalarySettings.FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new SalarySetting { UpdatedAt = clock.UtcNow };
            db.SalarySettings.Add(row);
            await db.SaveChangesAsync(ct);
        }

        return row;
    }

    public async Task<ServiceResult> SaveSettingAsync(int intervalMonths, int maxStep, CancellationToken ct = default)
    {
        var errors = new List<FieldError>();
        if (intervalMonths is < 1 or > 120)
        {
            errors.Add(new FieldError("Form.StepIntervalMonths", "Enter a number of months between 1 and 120."));
        }

        if (maxStep is < 1 or > 8)
        {
            errors.Add(new FieldError("Form.MaxStep", "The salary schedule goes up to eight steps, so enter 1 to 8."));
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        var row = await GetSettingAsync(ct);
        var lowered = maxStep < row.MaxStep;

        // The grid only draws the steps in use, so amounts above the new ceiling would become
        // invisible - and the next grid save would delete them silently. Remove them here, and say so.
        var stranded = lowered
            ? await db.SalaryMatrixCells.Where(c => c.Step > maxStep).ToListAsync(ct)
            : [];
        if (stranded.Count > 0)
        {
            db.SalaryMatrixCells.RemoveRange(stranded);
        }

        var held = lowered
            ? await db.EmployeeStepHistory.CountAsync(h => h.Step > maxStep, ct)
            : 0;

        row.StepIntervalMonths = intervalMonths;
        row.MaxStep = maxStep;
        row.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);

        var note = stranded.Count > 0
            ? $" {stranded.Count} amount{(stranded.Count == 1 ? "" : "s")} above step {maxStep} were removed from the schedules."
            : "";
        // Employees are left alone: their recorded history is a fact, not a setting.
        var warning = held > 0
            ? $" {held} employee step entr{(held == 1 ? "y is" : "ies are")} above step {maxStep} and were left as they are."
            : "";

        return ServiceResult.Ok($"Step increment settings saved.{note}{warning}");
    }

    // ------------------------------------------------------------------ lookup

    public async Task<SalarySnapshot?> GetSalaryAsync(int userId, DateOnly asOf, CancellationToken ct = default)
    {
        var step = await StepOnAsync(userId, asOf, ct);
        if (step is null)
        {
            return null;
        }

        var grade = await GradeForAsync(userId, step.PositionId, ct);
        if (grade is null)
        {
            return null;
        }

        var matrix = await MatrixOnAsync(asOf, ct);
        if (matrix is null)
        {
            return null;
        }

        var cell = await db.SalaryMatrixCells.AsNoTracking()
            .FirstOrDefaultAsync(c => c.SalaryMatrixId == matrix.Id && c.SalaryGrade == grade && c.Step == step.Step, ct);

        return cell is null
            ? null
            : new SalarySnapshot(cell.Amount, grade.Value, step.Step, asOf, matrix.Name, matrix.EffectiveFrom, step.EffectiveFrom);
    }

    public async Task<bool> SpansIncrementAsync(int userId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to <= from)
        {
            return false;
        }

        // A recorded change after the first day, or the next one falling due inside the period.
        var recorded = await db.EmployeeStepHistory.AsNoTracking()
            .AnyAsync(h => h.UserId == userId && h.EffectiveFrom > from && h.EffectiveFrom <= to, ct);
        if (recorded)
        {
            return true;
        }

        var current = await StepOnAsync(userId, from, ct);
        if (current is null)
        {
            return false;
        }

        var setting = await GetSettingAsync(ct);
        if (current.Step >= setting.MaxStep)
        {
            return false;
        }

        var due = current.EffectiveFrom.AddMonths(setting.StepIntervalMonths);
        return due > from && due <= to;
    }

    public async Task<IReadOnlyList<StepIncrementCandidate>> ListEligibleAsync(DateOnly asOf, CancellationToken ct = default)
    {
        var setting = await GetSettingAsync(ct);
        var matrix = await MatrixOnAsync(asOf, ct);
        var cells = matrix is null
            ? []
            : await db.SalaryMatrixCells.AsNoTracking().Where(c => c.SalaryMatrixId == matrix.Id).ToListAsync(ct);

        var staff = await db.Users.AsNoTracking()
            .Where(u => u.Status == UserStatuses.Active)
            .Select(u => new { u.Id, u.FirstName, u.MiddleName, u.LastName, u.Suffix, u.PositionId })
            .ToListAsync(ct);

        var history = await db.EmployeeStepHistory.AsNoTracking().ToListAsync(ct);
        var positions = await db.Positions.AsNoTracking().ToListAsync(ct);

        var output = new List<StepIncrementCandidate>();
        foreach (var person in staff)
        {
            var latest = history.Where(h => h.UserId == person.Id)
                .Where(h => h.EffectiveFrom <= asOf)
                .OrderByDescending(h => h.EffectiveFrom).ThenByDescending(h => h.Id)
                .FirstOrDefault();

            // No starting point recorded means nothing can be counted from; the history page says so.
            if (latest is null || latest.Step >= setting.MaxStep)
            {
                continue;
            }

            var due = latest.EffectiveFrom.AddMonths(setting.StepIntervalMonths);
            if (due > asOf)
            {
                continue;
            }

            var positionId = latest.PositionId ?? person.PositionId;
            var position = positions.FirstOrDefault(p => p.Id == positionId);
            decimal? Amount(int step) => position is null
                ? null
                : cells.FirstOrDefault(c => c.SalaryGrade == position.SalaryGrade && c.Step == step)?.Amount;

            output.Add(new StepIncrementCandidate(
                person.Id,
                NameText.FullName(person.FirstName, person.MiddleName, person.LastName, person.Suffix),
                position?.PositionName,
                position?.SalaryGrade,
                latest.Step,
                latest.Step + 1,
                latest.EffectiveFrom,
                due,
                MonthsBetween(due, asOf),
                Amount(latest.Step),
                Amount(latest.Step + 1)));
        }

        return [.. output.OrderBy(c => c.DueOn).ThenBy(c => c.FullName)];
    }

    // ------------------------------------------------------------------ history

    public async Task<StepHistoryView?> GetHistoryAsync(int userId, CancellationToken ct = default)
    {
        var person = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.FirstName, u.MiddleName, u.LastName, u.Suffix, u.PositionId })
            .FirstOrDefaultAsync(ct);
        if (person is null)
        {
            return null;
        }

        var setting = await GetSettingAsync(ct);
        var positions = await db.Positions.AsNoTracking().ToListAsync(ct);
        var rows = await db.EmployeeStepHistory.AsNoTracking()
            .Where(h => h.UserId == userId)
            .OrderByDescending(h => h.EffectiveFrom).ThenByDescending(h => h.Id)
            .ToListAsync(ct);

        var grantedBy = await db.Users.AsNoTracking()
            .Where(u => rows.Select(r => r.GrantedById).Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.MiddleName, u.LastName, u.Suffix })
            .ToListAsync(ct);

        var current = positions.FirstOrDefault(p => p.Id == person.PositionId);
        var view = new List<StepHistoryRow>();
        foreach (var row in rows)
        {
            var position = positions.FirstOrDefault(p => p.Id == (row.PositionId ?? person.PositionId));
            var matrix = await MatrixOnAsync(row.EffectiveFrom, ct);
            decimal? amount = null;
            if (matrix is not null && position is not null)
            {
                amount = (await db.SalaryMatrixCells.AsNoTracking().FirstOrDefaultAsync(
                    c => c.SalaryMatrixId == matrix.Id && c.SalaryGrade == position.SalaryGrade && c.Step == row.Step, ct))?.Amount;
            }

            var editor = grantedBy.FirstOrDefault(u => u.Id == row.GrantedById);
            view.Add(new StepHistoryRow(row.Id, row.Step, row.EffectiveFrom, row.Reason, position?.PositionName,
                row.Remarks, amount,
                editor is null ? null : NameText.FullName(editor.FirstName, editor.MiddleName, editor.LastName, editor.Suffix)));
        }

        var newest = rows.FirstOrDefault();
        var atMax = newest is not null && newest.Step >= setting.MaxStep;

        return new StepHistoryView(
            person.Id,
            NameText.FullName(person.FirstName, person.MiddleName, person.LastName, person.Suffix),
            current?.PositionName,
            current?.SalaryGrade,
            view,
            newest is null || atMax ? null : newest.EffectiveFrom.AddMonths(setting.StepIntervalMonths),
            atMax,
            setting.StepIntervalMonths,
            setting.MaxStep);
    }

    public async Task<ServiceResult> GrantStepAsync(StepGrantForm form, int grantedById, CancellationToken ct = default)
    {
        var setting = await GetSettingAsync(ct);
        var errors = new List<FieldError>();

        var person = await db.Users.FirstOrDefaultAsync(u => u.Id == form.UserId, ct);
        if (person is null)
        {
            return ServiceResult.Fail("That employee no longer exists.");
        }

        if (!int.TryParse(NameText.Clean(form.Step), NumberStyles.Integer, Inv, out var step)
            || step < 1 || step > setting.MaxStep)
        {
            errors.Add(new FieldError("Form.Step", $"Enter a step from 1 to {setting.MaxStep}."));
            step = 0;
        }

        if (!DateOnly.TryParse(NameText.Clean(form.EffectiveFrom), Inv, DateTimeStyles.None, out var effective))
        {
            errors.Add(new FieldError("Form.EffectiveFrom", "Enter the date this step takes effect."));
        }
        else if (effective > clock.Today.AddYears(1))
        {
            errors.Add(new FieldError("Form.EffectiveFrom", "That date is more than a year ahead."));
        }

        var reason = NameText.Clean(form.Reason);
        if (reason is null || !StepReasons.All.Contains(reason))
        {
            errors.Add(new FieldError("Form.Reason", "Choose why the step changed."));
        }

        var remarks = NameText.Clean(form.Remarks);
        if (remarks is { Length: > 500 })
        {
            errors.Add(new FieldError("Form.Remarks", "Keep the remarks to 500 characters or fewer."));
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        var existing = form.Id is int id ? await db.EmployeeStepHistory.FirstOrDefaultAsync(h => h.Id == id, ct) : null;
        if (form.Id is not null && existing is null)
        {
            return ServiceResult.Fail("That entry has already been removed.");
        }

        // The unique index would throw; this says why in words.
        var clash = await db.EmployeeStepHistory
            .AnyAsync(h => h.UserId == form.UserId && h.EffectiveFrom == effective && (existing == null || h.Id != existing.Id), ct);
        if (clash)
        {
            return ServiceResult.Fail([new FieldError("Form.EffectiveFrom",
                "There is already a step entry for that date. Edit that one instead.")]);
        }

        // Steps move forward in time; a later date must not carry a lower step than an earlier one.
        var before = await db.EmployeeStepHistory.AsNoTracking()
            .Where(h => h.UserId == form.UserId && h.EffectiveFrom < effective && (existing == null || h.Id != existing.Id))
            .OrderByDescending(h => h.EffectiveFrom).FirstOrDefaultAsync(ct);
        if (before is not null && reason != StepReasons.Correction && reason != StepReasons.Promotion && step < before.Step)
        {
            return ServiceResult.Fail([new FieldError("Form.Step",
                $"The step on {before.EffectiveFrom:MMM d, yyyy} is already {before.Step}. Use Correction or Promotion to lower it.")]);
        }

        var row = existing ?? new EmployeeStepHistory { UserId = form.UserId };
        row.Step = step;
        row.EffectiveFrom = effective;
        row.Reason = reason!;
        row.Remarks = remarks;
        // Snapshot the position: the three-year clock counts service in the position held now.
        row.PositionId = existing?.PositionId ?? person.PositionId;
        row.GrantedById = grantedById;
        row.GrantedAt = clock.UtcNow;

        if (existing is null)
        {
            db.EmployeeStepHistory.Add(row);
        }

        await db.SaveChangesAsync(ct);
        await SyncCurrentAsync(form.UserId, ct);

        return ServiceResult.Ok(existing is null
            ? $"Step {step} recorded, effective {effective:MMMM d, yyyy}."
            : "Step entry updated.");
    }

    public async Task<ServiceResult> DeleteStepAsync(int id, CancellationToken ct = default)
    {
        var row = await db.EmployeeStepHistory.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (row is null)
        {
            return ServiceResult.Ok("That entry has already been removed.");
        }

        var userId = row.UserId;
        db.EmployeeStepHistory.Remove(row);
        await db.SaveChangesAsync(ct);
        await SyncCurrentAsync(userId, ct);
        return ServiceResult.Ok("Step entry removed.");
    }

    // ------------------------------------------------------------------ internals

    /// <summary>Keeps User.StepIncrement / LastIncrementDate in step with the history that now owns them.</summary>
    private async Task SyncCurrentAsync(int userId, CancellationToken ct)
    {
        var person = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (person is null)
        {
            return;
        }

        var today = clock.Today;
        var latest = await db.EmployeeStepHistory.AsNoTracking()
            .Where(h => h.UserId == userId && h.EffectiveFrom <= today)
            .OrderByDescending(h => h.EffectiveFrom).ThenByDescending(h => h.Id)
            .FirstOrDefaultAsync(ct);

        person.StepIncrement = latest?.Step ?? 1;
        person.LastIncrementDate = latest?.EffectiveFrom;
        await db.SaveChangesAsync(ct);
    }

    private async Task<EmployeeStepHistory?> StepOnAsync(int userId, DateOnly asOf, CancellationToken ct) =>
        await db.EmployeeStepHistory.AsNoTracking()
            .Where(h => h.UserId == userId && h.EffectiveFrom <= asOf)
            .OrderByDescending(h => h.EffectiveFrom).ThenByDescending(h => h.Id)
            .FirstOrDefaultAsync(ct);

    private async Task<SalaryMatrix?> MatrixOnAsync(DateOnly asOf, CancellationToken ct) =>
        await db.SalaryMatrices.AsNoTracking()
            .Where(m => m.EffectiveFrom <= asOf)
            .OrderByDescending(m => m.EffectiveFrom)
            .FirstOrDefaultAsync(ct);

    private async Task<int?> GradeForAsync(int userId, int? historyPositionId, CancellationToken ct)
    {
        var positionId = historyPositionId;
        if (positionId is null)
        {
            positionId = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.PositionId).FirstOrDefaultAsync(ct);
        }

        return positionId is null
            ? null
            : await db.Positions.AsNoTracking().Where(p => p.Id == positionId).Select(p => (int?)p.SalaryGrade).FirstOrDefaultAsync(ct);
    }

    private static int MonthsBetween(DateOnly from, DateOnly to)
    {
        var months = ((to.Year - from.Year) * 12) + to.Month - from.Month;
        if (to.Day < from.Day)
        {
            months--;
        }

        return Math.Max(0, months);
    }
}