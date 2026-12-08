using System.ComponentModel.DataAnnotations;
using Erms.Models.Constants;

namespace Erms.Models.Entities;

/// <summary>Entities whose CreatedAt/UpdatedAt are stamped automatically (UTC) on SaveChanges.</summary>
public interface IHasTimestamps
{
    DateTime CreatedAt { get; set; }
    DateTime UpdatedAt { get; set; }
}

/// <summary>Rows that belong to exactly one employee. Used for cascade delete and ownership (IDOR) checks.</summary>
public interface IUserOwned
{
    int UserId { get; set; }
    User? User { get; set; }
}

/// <summary>Base for list-style PDS tables keyed by UserId.</summary>
public abstract class UserOwnedEntity : IUserOwned
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
}

/// <summary>Table: Users. Account + employee master record.</summary>
public class User : IHasTimestamps
{
    public int Id { get; set; }

    [MaxLength(100)] public string FirstName { get; set; } = string.Empty;
    [MaxLength(100)] public string? MiddleName { get; set; }
    [MaxLength(100)] public string LastName { get; set; } = string.Empty;
    [MaxLength(20)] public string? Suffix { get; set; }

    /// <summary>Username or employee ID number. Unique.</summary>
    [MaxLength(50)] public string Username { get; set; } = string.Empty;

    /// <summary>ASP.NET Core Identity password hash (PBKDF2). Never plain text.</summary>
    [MaxLength(255)] public string Password { get; set; } = string.Empty;

    /// <summary>1 = Employee, 2 = HR, 3 = Admin.</summary>
    public int RoleId { get; set; } = RoleIds.Employee;

    /// <summary>1 = Teaching, 0 = Non-Teaching. Synced from Positions.Category.</summary>
    public int EmployeeType { get; set; } = EmployeeTypes.NonTeaching;

    public int? PositionId { get; set; }
    public Position? Position { get; set; }

    public int? LearningAreaId { get; set; }
    public LearningArea? LearningArea { get; set; }

    [MaxLength(10)] public string Status { get; set; } = UserStatuses.Active;
    [MaxLength(255)] public string? SeparationReason { get; set; }
    public DateOnly? SeparationDate { get; set; }

    /// <summary>Stored lower-case. Unique when present.</summary>
    [MaxLength(150)] public string? Email { get; set; }
    [MaxLength(150)] public string? RecoveryEmail { get; set; }

    /// <summary>Salary step 1-8.</summary>
    public int StepIncrement { get; set; } = 1;
    public DateOnly? LastIncrementDate { get; set; }

    public bool MustChangePassword { get; set; } = true;

    public byte[]? ProfileImage { get; set; }
    [MaxLength(50)] public string? ImageType { get; set; }

    [MaxLength(150)] public string? EmergencyContactPerson { get; set; }
    [MaxLength(30)] public string? EmergencyContactNumber { get; set; }

    /// <summary>
    /// Rotated on password change, reset, deactivation or forced-change. Any auth cookie
    /// carrying an older stamp is rejected on its next request.
    /// </summary>
    [MaxLength(64)] public string SecurityStamp { get; set; } = NewSecurityStamp();

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public PdsPersonalInfo? PdsPersonalInfo { get; set; }
    public LeaveCreditBalance? LeaveCreditBalance { get; set; }

    public static string NewSecurityStamp() => Guid.NewGuid().ToString("N");
}

/// <summary>Table: Positions.</summary>
public class Position
{
    public int Id { get; set; }

    /// <summary>Unique, stored UPPERCASE.</summary>
    [MaxLength(150)] public string PositionName { get; set; } = string.Empty;

    /// <summary>"Teaching" or "Non-Teaching".</summary>
    [MaxLength(20)] public string Category { get; set; } = PositionCategories.Teaching;

    /// <summary>Salary Grade 1-33.</summary>
    public int SalaryGrade { get; set; }
}

/// <summary>Table: LearningAreas.</summary>
public class LearningArea
{
    public int Id { get; set; }

    /// <summary>Unique, stored UPPERCASE.</summary>
    [MaxLength(150)] public string Name { get; set; } = string.Empty;
}
