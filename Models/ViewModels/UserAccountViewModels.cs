using System.ComponentModel.DataAnnotations;
using Erms.Models.Constants;
using Erms.Services.Accounts;
using Erms.Services.Common;

namespace Erms.Models.ViewModels;

public sealed class CreateAccountInputModel
{
    [Display(Name = "Account type")]
    public int RoleId { get; set; } = RoleIds.Employee;

    [Required(ErrorMessage = "Enter a username or employee ID number.")]
    [StringLength(50, ErrorMessage = "Username must be 50 characters or fewer.")]
    [Display(Name = "Username / Employee ID No.")]
    public string Username { get; set; } = string.Empty;

    [StringLength(128)]
    [DataType(DataType.Password)]
    [Display(Name = "Temporary password")]
    public string? TemporaryPassword { get; set; }

    [Required(ErrorMessage = "First name is required.")]
    [StringLength(100)]
    [Display(Name = "First name")]
    public string FirstName { get; set; } = string.Empty;

    [StringLength(100)]
    [Display(Name = "Middle name")]
    public string? MiddleName { get; set; }

    [Required(ErrorMessage = "Last name is required.")]
    [StringLength(100)]
    [Display(Name = "Last name")]
    public string LastName { get; set; } = string.Empty;

    [StringLength(20)]
    [Display(Name = "Suffix (Jr., III)")]
    public string? Suffix { get; set; }

    [Display(Name = "Position")]
    public int? PositionId { get; set; }

    [Display(Name = "Learning area")]
    public int? LearningAreaId { get; set; }

    [StringLength(150)]
    [Display(Name = "E-mail")]
    public string? Email { get; set; }

    [StringLength(150)]
    [Display(Name = "Recovery e-mail (optional)")]
    public string? RecoveryEmail { get; set; }
}

public sealed class CreateAccountViewModel
{
    public required CreateAccountInputModel Form { get; init; }
    public required AccountFormOptions Options { get; init; }
}

public sealed class UserQuery
{
    /// <summary>all, staff (HR &amp; Admin), teaching, nonteaching, inactive.</summary>
    public string? Tab { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
}

public sealed class UserIndexViewModel
{
    public required UserQuery Query { get; init; }
    public required PagedResult<AccountListItem> Results { get; init; }
    public required IReadOnlyDictionary<string, int> TabCounts { get; init; }
    public NewAccountNotice? NewAccount { get; init; }
    public bool CanCreateStaff { get; init; }
}

/// <summary>Shown once after creation so HR/Admin can hand over the temporary password.</summary>
public sealed record NewAccountNotice(string FullName, string Username, string RoleLabel, string TemporaryPassword);

