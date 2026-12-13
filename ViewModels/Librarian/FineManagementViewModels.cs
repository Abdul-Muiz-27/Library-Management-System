namespace Library_Management_System.ViewModels.Librarian;

public sealed class FineAccountListViewModel
{
    public string? Search { get; set; }
    public string? Status { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
    public int TotalCount { get; set; }
    public IReadOnlyList<FineAccountListItemViewModel> Accounts { get; set; } = [];
}

public sealed class FineAccountListItemViewModel
{
    public int FineId { get; set; }
    public string BorrowerUserName { get; set; } = string.Empty;
    public string? BorrowerEmail { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public string ISBN { get; set; } = string.Empty;
    public string AccessionNumber { get; set; } = string.Empty;
    public decimal OutstandingAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class FineAccountDetailsViewModel
{
    public int FineId { get; set; }
    public string BorrowerUserName { get; set; } = string.Empty;
    public string? BorrowerEmail { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public string ISBN { get; set; } = string.Empty;
    public int BookCopyId { get; set; }
    public string AccessionNumber { get; set; } = string.Empty;
    public decimal OutstandingAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public IReadOnlyList<FineChargeHistoryItemViewModel> Charges { get; set; } = [];
}

public sealed class FineChargeHistoryItemViewModel
{
    public int FineChargeId { get; set; }
    public int BorrowingId { get; set; }
    public DateTime IssuedAtUtc { get; set; }
    public DateTime DueAtUtc { get; set; }
    public DateTime ReturnedAtUtc { get; set; }
    public long CompletedOverdueHours { get; set; }
    public decimal BookPriceSnapshot { get; set; }
    public decimal FineRateSnapshot { get; set; }
    public decimal ChargeAmount { get; set; }
    public DateTime CalculatedAtUtc { get; set; }
}

public sealed class MarkFinePaidViewModel
{
    public int FineId { get; set; }
    public string BorrowerUserName { get; set; } = string.Empty;
    public string BookTitle { get; set; } = string.Empty;
    public string AccessionNumber { get; set; } = string.Empty;
    public decimal OutstandingAmount { get; set; }
    public string ConfirmationToken { get; set; } = string.Empty;
    public bool ConfirmCashReceived { get; set; }
    public string? Message { get; set; }
}
