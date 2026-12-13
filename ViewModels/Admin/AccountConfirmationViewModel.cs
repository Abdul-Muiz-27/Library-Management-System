using System.ComponentModel.DataAnnotations;

namespace Library_Management_System.ViewModels.Admin;

public sealed class AccountConfirmationViewModel
{
    public string Id { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public bool IsActive { get; set; }

    public bool HasTransactionHistory { get; set; }

    [Display(Name = "I understand this action")]
    public bool Confirm { get; set; }
}
