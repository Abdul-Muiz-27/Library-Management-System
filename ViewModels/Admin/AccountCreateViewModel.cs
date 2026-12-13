using System.ComponentModel.DataAnnotations;
using Library_Management_System.Security;

namespace Library_Management_System.ViewModels.Admin;

public sealed class AccountCreateViewModel
{
    [Required]
    [StringLength(256)]
    [Display(Name = "Username")]
    public string UserName { get; set; } = string.Empty;

    [EmailAddress]
    [StringLength(256)]
    public string? Email { get; set; }

    [Required]
    [MinLength(12, ErrorMessage = "The password must be at least 12 characters long.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Required]
    [Compare(nameof(Password))]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Required]
    [RegularExpression("^(Librarian|User)$", ErrorMessage = "Choose Librarian or User.")]
    public string Role { get; set; } = ApplicationRoles.User;
}
