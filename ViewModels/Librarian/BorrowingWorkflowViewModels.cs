using System.ComponentModel.DataAnnotations;

namespace Library_Management_System.ViewModels.Librarian;

public sealed class IssueUserSearchViewModel
{
    public string? Search { get; set; }
    public IReadOnlyList<IssueUserListItemViewModel> Users { get; set; } = [];
}

public sealed class IssueUserListItemViewModel
{
    public string Id { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public bool IsActive { get; set; }
}

public sealed class SelectIssueUserViewModel
{
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public bool IsActive { get; set; }
    public int ActiveBorrowingCount { get; set; }
    public bool IsEligible { get; set; }
    public IReadOnlyList<string> EligibilityMessages { get; set; } = [];
    public string? CopySearch { get; set; }
    public IReadOnlyList<AvailableCopyViewModel> AvailableCopies { get; set; } = [];
}

public sealed class AvailableCopyViewModel
{
    public int BookCopyId { get; set; }
    public string AccessionNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ISBN { get; set; } = string.Empty;
    public decimal CurrentPrice { get; set; }
}

public sealed class IssueConfirmationViewModel
{
    [Required]
    public string UserId { get; set; } = string.Empty;

    [Range(1, int.MaxValue)]
    public int BookCopyId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ISBN { get; set; } = string.Empty;
    public string AccessionNumber { get; set; } = string.Empty;
    public decimal CurrentPrice { get; set; }
    public bool IsEligible { get; set; }
    public IReadOnlyList<string> EligibilityMessages { get; set; } = [];
    public string? OperationError { get; set; }
}

public sealed class BorrowingSearchViewModel
{
    public string? Search { get; set; }
    public bool ActiveOnly { get; set; }
    public IReadOnlyList<BorrowingListItemViewModel> Borrowings { get; set; } = [];
    public string PakistanTimeZoneName { get; set; } = string.Empty;
}

public sealed class BorrowingListItemViewModel
{
    public int BorrowingId { get; set; }
    public string BorrowerName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ISBN { get; set; } = string.Empty;
    public string AccessionNumber { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime IssuedAtPakistan { get; set; }
    public DateTime DueAtPakistan { get; set; }
}

public sealed class BorrowingDetailsViewModel
{
    public int BorrowingId { get; set; }
    public string BorrowerName { get; set; } = string.Empty;
    public string BorrowerEmail { get; set; } = string.Empty;
    public string IssuedByName { get; set; } = string.Empty;
    public string? ReceivedByName { get; set; }
    public int BookCopyId { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public string ISBN { get; set; } = string.Empty;
    public string AccessionNumber { get; set; } = string.Empty;
    public string CopyStatus { get; set; } = string.Empty;
    public DateTime IssuedAtPakistan { get; set; }
    public DateTime DueAtPakistan { get; set; }
    public DateTime? ReturnedAtPakistan { get; set; }
    public decimal BookPriceSnapshot { get; set; }
    public decimal FineRateSnapshot { get; set; }
    public string Status { get; set; } = string.Empty;
    public long? CompletedOverdueHours { get; set; }
    public decimal? ChargeAmount { get; set; }
    public string? FineStatus { get; set; }
    public decimal? FineOutstandingAmount { get; set; }
    public string PakistanTimeZoneName { get; set; } = string.Empty;
}

public sealed class ReturnResultViewModel
{
    public int BorrowingId { get; set; }
    public string BorrowerName { get; set; } = string.Empty;
    public string BookTitle { get; set; } = string.Empty;
    public string AccessionNumber { get; set; } = string.Empty;
    public DateTime ReturnedAtPakistan { get; set; }
    public long? CompletedOverdueHours { get; set; }
    public decimal? NewChargeAmount { get; set; }
    public string? FineStatus { get; set; }
    public decimal? OutstandingAmount { get; set; }
    public string PakistanTimeZoneName { get; set; } = string.Empty;
}
