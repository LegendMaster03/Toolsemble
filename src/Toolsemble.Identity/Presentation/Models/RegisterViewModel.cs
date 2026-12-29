using System.ComponentModel.DataAnnotations;

namespace Toolsemble.Identity;

/// <summary>
/// Global human registration form, shared by normal site modes. Registering
/// does not automatically grant site-scoped roles or external activations.
/// </summary>
public sealed class RegisterViewModel
{
    [Required]
    [StringLength(FrameworkAccountLimits.DisplayNameMaxLength, MinimumLength = 1)]
    [Display(Name = "Display name")]
    public string DisplayName { get; set; } = string.Empty;

    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Required]
    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = string.Empty;
}
