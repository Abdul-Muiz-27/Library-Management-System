namespace Library_Management_System.ViewModels.Librarian;

public sealed class BookCopiesViewModel
{
    public int BookId { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public bool BookIsActive { get; set; }
    public string? Search { get; set; }
    public IReadOnlyList<BookCopyListItemViewModel> Copies { get; set; } = [];
}

public sealed class BookCopyListItemViewModel
{
    public int BookCopyId { get; set; }
    public string AccessionNumber { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}
