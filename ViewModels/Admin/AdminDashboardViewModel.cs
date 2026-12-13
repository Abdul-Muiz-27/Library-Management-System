namespace Library_Management_System.ViewModels.Admin;

public sealed class AdminDashboardViewModel
{
    public int TotalAccounts { get; set; }
    public int ActiveAccounts { get; set; }
    public int DeactivatedAccounts { get; set; }
    public int AdminAccounts { get; set; }
    public int LibrarianAccounts { get; set; }
    public int UserAccounts { get; set; }

    public int ActiveBookTitles { get; set; }
    public int TotalPhysicalCopies { get; set; }
    public int AvailableCopies { get; set; }
    public int BorrowedCopies { get; set; }
    public int ActiveBorrowings { get; set; }
    public int OverdueActiveBorrowings { get; set; }

    public int TotalFineAccounts { get; set; }
    public int PaidFineAccounts { get; set; }
    public int UnpaidFineAccounts { get; set; }
    public decimal UnpaidFineBalance { get; set; }

    public string PakistanTimeZoneName { get; set; } = string.Empty;
    public IReadOnlyList<AdminRecentAuditViewModel> RecentAuditActivity { get; set; } = [];
}

public sealed class AdminRecentAuditViewModel
{
    public string ActorName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string RecordIdentifier { get; set; } = string.Empty;
    public DateTime OccurredAtPakistan { get; set; }
}
