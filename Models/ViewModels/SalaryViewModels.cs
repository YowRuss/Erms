using Erms.Services.Salary;

namespace Erms.Models.ViewModels;

/// <summary>The salary schedules list, newest first.</summary>
public sealed class SalaryMatrixListViewModel
{
    public required IReadOnlyList<SalaryMatrixSummary> Matrices { get; init; }
    public required SalaryMatrixForm Form { get; init; }
    public required int IntervalMonths { get; init; }
    public required int MaxStep { get; init; }
    public DateTime? LastScanAt { get; init; }
    public int LastScanEligible { get; init; }
}

/// <summary>One schedule: its details, its grid, and the paste box.</summary>
public sealed class SalaryMatrixEditViewModel
{
    public required SalaryMatrixDetail Detail { get; init; }
    public required SalaryMatrixForm Form { get; init; }
    public string? Pasted { get; set; }
    public required int Steps { get; init; }
    /// <summary>Other schedules that have amounts, offered as a starting point for this one.</summary>
    public IReadOnlyList<SalaryMatrixSummary> Others { get; init; } = [];
}

/// <summary>The pending step increments worklist.</summary>
public sealed class StepIncrementListViewModel
{
    public required IReadOnlyList<StepIncrementCandidate> Candidates { get; init; }
    public required DateOnly AsOf { get; init; }
    public required int IntervalMonths { get; init; }
    public DateTime? LastScanAt { get; init; }
    public bool HasMatrix { get; init; }
}

/// <summary>One employee's step history, with the add/edit form.</summary>
public sealed class StepHistoryViewModel
{
    public required StepHistoryView History { get; init; }
    public required StepGrantForm Form { get; init; }
    public required bool HasMatrix { get; init; }
}