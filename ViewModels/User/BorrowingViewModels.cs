namespace Library_Management_System.ViewModels.User;

public sealed class UserDashboardViewModel
{
    public IReadOnlyList<UserBorrowingViewModel> ActiveBorrowings { get; set; } = [];
    public int ReturnedBorrowingCount { get; set; }
    public int FineAccountCount { get; set; }
    public string PakistanTimeZoneName { get; set; } = string.Empty;
}

public sealed class UserBorrowingsViewModel
{
    public IReadOnlyList<UserBorrowingViewModel> Borrowings { get; set; } = [];
    public string PakistanTimeZoneName { get; set; } = string.Empty;
}

public sealed class UserBorrowingViewModel
{
    public int BorrowingId { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public string ISBN { get; set; } = string.Empty;
    public string AccessionNumber { get; set; } = string.Empty;
    public DateTime IssuedAtPakistan { get; set; }
    public DateTime DueAtPakistan { get; set; }
    public DateTime? ReturnedAtPakistan { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? TimeStatusText { get; set; }
    public bool IsOverdue { get; set; }
}
