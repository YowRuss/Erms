using System.ComponentModel.DataAnnotations;
using Erms.Services.Auth;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Erms.Models.ViewModels;

public sealed class LoginViewModel
{
    [Required(ErrorMessage = "Enter your username, ID number or e-mail.")]
    [StringLength(150)]
    [Display(Name = "Username / ID No. or E-mail")]
    public string Login { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter your password.")]
    [DataType(DataType.Password)]
    [StringLength(128)]
    public string Password { get; set; } = string.Empty;

    public string? ReturnUrl { get; set; }
}

public sealed class ChangePasswordViewModel
{
    /// <summary>Required for a voluntary change; not asked during the forced first-login change.</summary>
    [DataType(DataType.Password)]
    [Display(Name = "Current password")]
    public string? CurrentPassword { get; set; }

    [Required(ErrorMessage = "Enter a new password.")]
    [StringLength(128, MinimumLength = PasswordPolicy.MinimumLength, ErrorMessage = "Password must be at least {2} characters.")]
    [DataType(DataType.Password)]
    [Display(Name = "New password")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Confirm your new password.")]
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords do not match.")]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm new password")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [BindNever]
    public bool IsForced { get; set; }
}

public sealed class ForgotPasswordViewModel
{
    [Required(ErrorMessage = "Enter your username, ID number or e-mail.")]
    [StringLength(150)]
    [Display(Name = "Username / ID No. or E-mail")]
    public string Login { get; set; } = string.Empty;
}

public sealed class ResetPasswordViewModel
{
    [Required]
    public string Token { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a new password.")]
    [StringLength(128, MinimumLength = PasswordPolicy.MinimumLength, ErrorMessage = "Password must be at least {2} characters.")]
    [DataType(DataType.Password)]
    [Display(Name = "New password")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Confirm your new password.")]
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords do not match.")]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm new password")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [BindNever]
    public bool IsTokenValid { get; set; } = true;
}

public sealed class ErrorViewModel
{
    public int StatusCode { get; init; }
    public string Title { get; init; } = "Something went wrong";
    public string Message { get; init; } = "An unexpected error occurred.";
    public string? RequestId { get; init; }
}
