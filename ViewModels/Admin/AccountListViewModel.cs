namespace Library_Management_System.ViewModels.Admin;

public sealed class AccountListViewModel
{
    public string? Search { get; set; }

    public bool? IsActive { get; set; }

    public IReadOnlyList<AccountListItemViewModel> Accounts { get; set; } = [];
}

public sealed class AccountListItemViewModel
{
    public string Id { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string? Email { get; set; }

    public string Roles { get; set; } = string.Empty;

    public bool IsActive { get; set; }
}
