using System.ComponentModel.DataAnnotations;

namespace Toolsemble.Identity;

/// <summary>Self-service deletion requires the signed-in account password.</summary>
public sealed class DeleteAccountViewModel
{
    [Required]
    [DataType(DataType.Password)]
    [Display(Name = "Password")]
    public string Password { get; set; } = string.Empty;
}
