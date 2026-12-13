using System.ComponentModel.DataAnnotations;

namespace Library_Management_System.ViewModels.Admin;

public sealed class AccountEditViewModel
{
    [Required]
    public string Id { get; set; } = string.Empty;

    [Required]
    [StringLength(256)]
    [Display(Name = "Username")]
    public string UserName { get; set; } = string.Empty;

    [EmailAddress]
    [StringLength(256)]
    public string? Email { get; set; }

    [Required]
    public string Role { get; set; } = string.Empty;
}
