namespace Library_Management_System.ViewModels.Librarian;

public sealed class BookCopyDeleteViewModel
{
    public int BookCopyId { get; set; }
    public int BookId { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public string AccessionNumber { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool HasBorrowingHistory { get; set; }
    public bool HasFineRecords { get; set; }
    public bool CanDelete => !HasBorrowingHistory && !HasFineRecords;
}
