using System.Globalization;
using System.Text.RegularExpressions;
using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Entities;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.Salary;

/// <summary>The SG x Step schedules themselves: one per issuance, each effective from a date.</summary>
public interface ISalaryMatrixService
{
    Task<IReadOnlyList<SalaryMatrixSummary>> ListAsync(CancellationToken ct = default);
    Task<SalaryMatrixDetail?> GetAsync(int id, CancellationToken ct = default);

    /// <summary>How many step columns are in use, from the settings row.</summary>
    Task<int> StepsAsync(CancellationToken ct = default);

    Task<ServiceResult<int>> SaveAsync(SalaryMatrixForm form, int editorId, CancellationToken ct = default);

    /// <summary>Replaces every cell of a matrix from a pasted table. All or nothing.</summary>
    Task<ServiceResult> ImportCellsAsync(int matrixId, string? pasted, CancellationToken ct = default);

    /// <summary>
    /// Saves the grid as edited. The posted set is the whole schedule: a grade removed from the grid
    /// is removed from the schedule, and a blank cell is deleted. Same rule as the paste, so the two
    /// ways of editing cannot mean different things.
    /// </summary>
    Task<ServiceResult> SaveCellsAsync(int matrixId, IReadOnlyDictionary<string, string?> cells, CancellationToken ct = default);

    /// <summary>Copies every amount from another schedule, optionally raised by a percentage.</summary>
    Task<ServiceResult> CopyFromAsync(int matrixId, int sourceId, string? percent, CancellationToken ct = default);

    Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default);
}

public sealed record SalaryMatrixSummary(
    int Id, string Name, DateOnly EffectiveFrom, string? Source, int CellCount, int GradeCount, bool IsCurrent);

public sealed record SalaryMatrixDetail(
    int Id, string Name, DateOnly EffectiveFrom, string? Source,
    IReadOnlyList<SalaryMatrixGradeRow> Grades, int CellCount);

public sealed record SalaryMatrixGradeRow(int SalaryGrade, IReadOnlyList<decimal?> Steps);

public sealed class SalaryMatrixForm
{
    public int? Id { get; set; }
    public string? Name { get; set; }
    public string? EffectiveFrom { get; set; }
    public string? Source { get; set; }
}

public sealed class SalaryMatrixService(ErmsDbContext db, IAppClock clock) : ISalaryMatrixService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static ServiceResult<int> Failed(IEnumerable<FieldError> errors)
    {
        var result = new ServiceResult<int>();
        result.Errors.AddRange(errors);
        return result;
    }

    /// <summary>The widest the SSL goes. How many are actually in use is SalarySetting.MaxStep.</summary>
    public const int MaxSteps = 8;
    public const int MaxGrade = 33;

    /// <summary>
    /// How many step columns this office uses, from the settings row. Everything that draws, parses
    /// or validates a step reads it here, so changing the setting changes all of them at once.
    /// </summary>
    public async Task<int> StepsAsync(CancellationToken ct = default)
    {
        var configured = await db.SalarySettings.AsNoTracking().Select(x => (int?)x.MaxStep).FirstOrDefaultAsync(ct);
        return configured is >= 1 and <= MaxSteps ? configured.Value : MaxSteps;
    }

    public async Task<IReadOnlyList<SalaryMatrixSummary>> ListAsync(CancellationToken ct = default)
    {
        var today = clock.Today;
        var matrices = await db.SalaryMatrices.AsNoTracking().OrderByDescending(m => m.EffectiveFrom).ToListAsync(ct);
        var counts = await db.SalaryMatrixCells.AsNoTracking()
            .GroupBy(c => c.SalaryMatrixId)
            .Select(g => new { Id = g.Key, Cells = g.Count(), Grades = g.Select(c => c.SalaryGrade).Distinct().Count() })
            .ToListAsync(ct);

        // The one in force today is the newest that has already started.
        var currentId = matrices.FirstOrDefault(m => m.EffectiveFrom <= today)?.Id;

        return [.. matrices.Select(m =>
        {
            var count = counts.FirstOrDefault(c => c.Id == m.Id);
            return new SalaryMatrixSummary(m.Id, m.Name, m.EffectiveFrom, m.Source,
                count?.Cells ?? 0, count?.Grades ?? 0, m.Id == currentId);
        })];
    }

    public async Task<SalaryMatrixDetail?> GetAsync(int id, CancellationToken ct = default)
    {
        var matrix = await db.SalaryMatrices.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct);
        if (matrix is null)
        {
            return null;
        }

        var cells = await db.SalaryMatrixCells.AsNoTracking().Where(c => c.SalaryMatrixId == id).ToListAsync(ct);
        var steps = await StepsAsync(ct);
        var grades = new List<SalaryMatrixGradeRow>();
        for (var grade = 1; grade <= MaxGrade; grade++)
        {
            var row = new decimal?[steps];
            for (var step = 1; step <= steps; step++)
            {
                row[step - 1] = cells.FirstOrDefault(c => c.SalaryGrade == grade && c.Step == step)?.Amount;
            }

            grades.Add(new SalaryMatrixGradeRow(grade, row));
        }

        return new SalaryMatrixDetail(matrix.Id, matrix.Name, matrix.EffectiveFrom, matrix.Source, grades, cells.Count);
    }

    public async Task<ServiceResult<int>> SaveAsync(SalaryMatrixForm form, int editorId, CancellationToken ct = default)
    {
        var errors = new List<FieldError>();

        var name = NameText.Clean(form.Name);
        if (name is null)
        {
            errors.Add(new FieldError("Form.Name", "Name the schedule, e.g. SSL V Tranche 3."));
        }
        else if (name.Length > 150)
        {
            errors.Add(new FieldError("Form.Name", "Keep the name to 150 characters or fewer."));
        }

        if (!DateOnly.TryParse(NameText.Clean(form.EffectiveFrom), Inv, DateTimeStyles.None, out var effective))
        {
            errors.Add(new FieldError("Form.EffectiveFrom", "Enter the date this schedule takes effect."));
        }

        var source = NameText.Clean(form.Source);
        if (source is { Length: > 500 })
        {
            errors.Add(new FieldError("Form.Source", "Keep the source to 500 characters or fewer."));
        }

        if (errors.Count > 0)
        {
            return Failed(errors);
        }

        var existing = form.Id is int id ? await db.SalaryMatrices.FirstOrDefaultAsync(m => m.Id == id, ct) : null;
        if (form.Id is not null && existing is null)
        {
            return Failed([new FieldError("", "That schedule has already been removed.")]);
        }

        var clash = await db.SalaryMatrices
            .AnyAsync(m => m.EffectiveFrom == effective && (existing == null || m.Id != existing.Id), ct);
        if (clash)
        {
            return Failed([new FieldError("Form.EffectiveFrom",
                "Another schedule already starts on that date. Two cannot be in force at once.")]);
        }

        var row = existing ?? new SalaryMatrix { CreatedById = editorId, CreatedAt = clock.UtcNow };
        row.Name = name!;
        row.EffectiveFrom = effective;
        row.Source = source;

        if (existing is null)
        {
            db.SalaryMatrices.Add(row);
        }

        await db.SaveChangesAsync(ct);
        return ServiceResult<int>.Ok(row.Id, existing is null ? "Schedule created. Now paste its amounts." : "Schedule saved.");
    }

    public async Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default)
    {
        var row = await db.SalaryMatrices.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (row is null)
        {
            return ServiceResult.Ok("That schedule has already been removed.");
        }

        db.SalaryMatrices.Remove(row);
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Schedule removed.");
    }

    public async Task<ServiceResult> SaveCellsAsync(
        int matrixId, IReadOnlyDictionary<string, string?> cells, CancellationToken ct = default)
    {
        var matrix = await db.SalaryMatrices.FirstOrDefaultAsync(m => m.Id == matrixId, ct);
        if (matrix is null)
        {
            return ServiceResult.Fail("That schedule has already been removed.");
        }

        var steps = await StepsAsync(ct);
        var parsed = new List<SalaryMatrixCell>();
        var errors = new List<FieldError>();

        foreach (var (key, raw) in cells)
        {
            // Keys are "grade-step", e.g. "11-3".
            var parts = key.Split('-');
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.Integer, Inv, out var grade)
                || !int.TryParse(parts[1], NumberStyles.Integer, Inv, out var step)
                || grade is < 1 or > MaxGrade || step < 1 || step > steps)
            {
                continue;
            }

            var value = NameText.Clean(raw)?.Replace(",", "").Replace("\u20b1", "");
            if (value is null)
            {
                continue;   // a blank cell is a deleted cell
            }

            if (!decimal.TryParse(value, NumberStyles.Number, Inv, out var amount) || amount <= 0)
            {
                errors.Add(new FieldError($"Cells[{key}]", $"SG {grade} step {step} is not an amount."));
                continue;
            }

            parsed.Add(new SalaryMatrixCell { SalaryMatrixId = matrixId, SalaryGrade = grade, Step = step, Amount = amount });
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        // A grid that posts nothing is far more likely to be a broken page than a real wipe.
        if (parsed.Count == 0)
        {
            return ServiceResult.Fail([new FieldError("", "Nothing to save. To empty the schedule, remove it instead.")]);
        }

        var old = await db.SalaryMatrixCells.Where(c => c.SalaryMatrixId == matrixId).ToListAsync(ct);
        db.SalaryMatrixCells.RemoveRange(old);
        db.SalaryMatrixCells.AddRange(parsed);
        await db.SaveChangesAsync(ct);

        var grades = parsed.Select(c => c.SalaryGrade).Distinct().Count();
        return ServiceResult.Ok($"Saved. {grades} salary grade{(grades == 1 ? "" : "s")}, {parsed.Count} amounts.");
    }

    public async Task<ServiceResult> CopyFromAsync(int matrixId, int sourceId, string? percent, CancellationToken ct = default)
    {
        if (sourceId == matrixId)
        {
            return ServiceResult.Fail([new FieldError("Copy.SourceId", "Choose a different schedule to copy from.")]);
        }

        var target = await db.SalaryMatrices.FirstOrDefaultAsync(m => m.Id == matrixId, ct);
        var source = await db.SalaryMatrices.AsNoTracking().FirstOrDefaultAsync(m => m.Id == sourceId, ct);
        if (target is null || source is null)
        {
            return ServiceResult.Fail("That schedule has already been removed.");
        }

        var raise = 0m;
        if (NameText.Clean(percent) is { } text
            && (!decimal.TryParse(text.Replace("%", ""), NumberStyles.Number, Inv, out raise) || raise is < -100m or > 500m))
        {
            return ServiceResult.Fail([new FieldError("Copy.Percent", "Enter a percentage between -100 and 500, or leave it blank.")]);
        }

        var steps = await StepsAsync(ct);
        var cells = await db.SalaryMatrixCells.AsNoTracking()
            .Where(c => c.SalaryMatrixId == sourceId && c.Step <= steps).ToListAsync(ct);
        if (cells.Count == 0)
        {
            return ServiceResult.Fail([new FieldError("Copy.SourceId", $"{source.Name} has no amounts to copy.")]);
        }

        var old = await db.SalaryMatrixCells.Where(c => c.SalaryMatrixId == matrixId).ToListAsync(ct);
        db.SalaryMatrixCells.RemoveRange(old);
        db.SalaryMatrixCells.AddRange(cells.Select(c => new SalaryMatrixCell
        {
            SalaryMatrixId = matrixId,
            SalaryGrade = c.SalaryGrade,
            Step = c.Step,
            // Rounded to the peso: the circulars publish whole pesos, and a stray centavo would print.
            Amount = Math.Round(c.Amount * (1m + (raise / 100m)), 0, MidpointRounding.AwayFromZero),
        }));
        await db.SaveChangesAsync(ct);

        return ServiceResult.Ok(raise == 0m
            ? $"Copied {cells.Count} amounts from {source.Name}. Check them before anyone relies on them."
            : $"Copied {cells.Count} amounts from {source.Name} and raised them by {raise:0.##}%. Check them against the circular.");
    }

    /// <summary>
    /// Reads a pasted table: one line per grade, the grade first and then its eight steps. Tabs,
    /// commas, pesos and spaces are all tolerated, because this is pasted straight out of the circular.
    /// Nothing is written unless every line reads cleanly.
    /// </summary>
    public async Task<ServiceResult> ImportCellsAsync(int matrixId, string? pasted, CancellationToken ct = default)
    {
        var matrix = await db.SalaryMatrices.FirstOrDefaultAsync(m => m.Id == matrixId, ct);
        if (matrix is null)
        {
            return ServiceResult.Fail("That schedule has already been removed.");
        }

        if (NameText.Clean(pasted) is null)
        {
            return ServiceResult.Fail([new FieldError("Form.Pasted", "Paste the table first.")]);
        }

        var steps = await StepsAsync(ct);
        var parsed = new List<SalaryMatrixCell>();
        var seen = new HashSet<(int Grade, int Step)>();
        var problems = new List<string>();
        var lineNumber = 0;

        foreach (var raw in pasted!.Replace("\r\n", "\n").Split('\n'))
        {
            lineNumber++;
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            // A header row ("Grade  Step 1  Step 2 ...") carries no digits worth reading.
            var numbers = Regex.Matches(line, @"-?\d[\d,]*(?:\.\d+)?")
                .Select(m => m.Value.Replace(",", ""))
                .ToList();

            if (numbers.Count == 0)
            {
                continue;
            }

            if (line.StartsWith("step", StringComparison.OrdinalIgnoreCase) || numbers.Count < 2)
            {
                problems.Add($"Line {lineNumber}: expected a grade and {steps} amounts.");
                continue;
            }

            if (!int.TryParse(numbers[0], NumberStyles.Integer, Inv, out var grade) || grade is < 1 or > MaxGrade)
            {
                problems.Add($"Line {lineNumber}: \"{numbers[0]}\" is not a salary grade from 1 to {MaxGrade}.");
                continue;
            }

            var amounts = numbers.Skip(1).ToList();
            if (amounts.Count != steps)
            {
                problems.Add($"Line {lineNumber}: grade {grade} has {amounts.Count} amounts, expected {steps}.");
                continue;
            }

            for (var step = 1; step <= steps; step++)
            {
                if (!decimal.TryParse(amounts[step - 1], NumberStyles.Number, Inv, out var amount) || amount <= 0)
                {
                    problems.Add($"Line {lineNumber}: step {step} of grade {grade} is not an amount.");
                    continue;
                }

                if (!seen.Add((grade, step)))
                {
                    problems.Add($"Line {lineNumber}: grade {grade} appears more than once.");
                    continue;
                }

                parsed.Add(new SalaryMatrixCell { SalaryMatrixId = matrixId, SalaryGrade = grade, Step = step, Amount = amount });
            }
        }

        if (problems.Count > 0)
        {
            return ServiceResult.Fail([new FieldError("Form.Pasted",
                string.Join(" ", problems.Take(5)) + (problems.Count > 5 ? $" (+{problems.Count - 5} more)" : ""))]);
        }

        if (parsed.Count == 0)
        {
            return ServiceResult.Fail([new FieldError("Form.Pasted", "Nothing in that paste looked like a salary table.")]);
        }

        var old = await db.SalaryMatrixCells.Where(c => c.SalaryMatrixId == matrixId).ToListAsync(ct);
        db.SalaryMatrixCells.RemoveRange(old);
        db.SalaryMatrixCells.AddRange(parsed);
        await db.SaveChangesAsync(ct);

        var grades = parsed.Select(c => c.SalaryGrade).Distinct().Count();
        return ServiceResult.Ok($"{grades} salary grades loaded ({parsed.Count} amounts).");
    }
}