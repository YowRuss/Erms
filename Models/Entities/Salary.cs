using System.ComponentModel.DataAnnotations;

namespace Erms.Models.Entities;

/// <summary>
/// Table: SalaryMatrices. One issuance of the Salary Standardization Law schedule - a tranche.
/// Effective-dated, because what an employee earned on a past date is the matrix in force that day,
/// not today's. Leave forms and service records printed years later must still show the old figure.
/// </summary>
public class SalaryMatrix
{
    public int Id { get; set; }

    /// <summary>As the issuance names it, e.g. "SSL V Tranche 3".</summary>
    [MaxLength(150)] public string Name { get; set; } = string.Empty;

    /// <summary>The first day this schedule applies. Unique: two schedules cannot start the same day.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>Where the figures came from, e.g. the DBM circular number.</summary>
    [MaxLength(500)] public string? Source { get; set; }

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }

    public ICollection<SalaryMatrixCell> Cells { get; set; } = [];
}

/// <summary>Table: SalaryMatrixCells. One Salary Grade / Step amount within a matrix.</summary>
public class SalaryMatrixCell
{
    public int Id { get; set; }
    public int SalaryMatrixId { get; set; }
    public SalaryMatrix? SalaryMatrix { get; set; }

    /// <summary>1-33.</summary>
    public int SalaryGrade { get; set; }

    /// <summary>1-8.</summary>
    public int Step { get; set; }

    /// <summary>Monthly basic salary in pesos.</summary>
    public decimal Amount { get; set; }
}

/// <summary>
/// Table: EmployeeStepHistory. Effective-dated step changes, one row per change.
/// The current step is the latest row on or before today; the step on any past date is the latest
/// row on or before that date. <see cref="User.StepIncrement"/> stays as the quick current value.
/// </summary>
public class EmployeeStepHistory
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>
    /// The position held when this step took effect. CSC-DBM JC No. 1 s. 2012 counts service "in the
    /// present position", so a move to another item restarts the three-year clock.
    /// </summary>
    public int? PositionId { get; set; }
    public Position? Position { get; set; }

    /// <summary>1-8.</summary>
    public int Step { get; set; }

    /// <summary>The first day this step applies. One row per employee per date.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>See <see cref="Erms.Models.Constants.StepReasons"/>.</summary>
    [MaxLength(20)] public string Reason { get; set; } = string.Empty;

    [MaxLength(500)] public string? Remarks { get; set; }

    public int? GrantedById { get; set; }
    public DateTime GrantedAt { get; set; }
}

/// <summary>Table: SalarySettings. Single row, like LeaveCreditSetting.</summary>
public class SalarySetting
{
    public int Id { get; set; }

    /// <summary>
    /// Months of continuous satisfactory service before the next step. CSC-DBM JC No. 1 s. 2012
    /// says three years; it is a setting because circulars change and this one must not need a build.
    /// </summary>
    public int StepIntervalMonths { get; set; } = 36;

    /// <summary>The highest step length of service can reach. 8 under the SSL.</summary>
    public int MaxStep { get; set; } = 8;

    /// <summary>When the nightly scan last ran, so HR can tell a quiet list from a stalled job.</summary>
    public DateTime? LastScanAt { get; set; }

    /// <summary>How many employees the last scan found eligible.</summary>
    public int LastScanEligible { get; set; }

    public DateTime UpdatedAt { get; set; }
}