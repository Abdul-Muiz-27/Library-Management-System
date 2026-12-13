namespace Library_Management_System.ViewModels.Librarian;

public sealed class BookListViewModel
{
    public string? Search { get; set; }
    public bool? IsActive { get; set; }
    public IReadOnlyList<BookListItemViewModel> Books { get; set; } = [];
}

public sealed class BookListItemViewModel
{
    public int BookId { get; set; }
    public string ISBN { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? AuthorNames { get; set; }
    public string? Category { get; set; }
    public string? Publisher { get; set; }
    public decimal CurrentPrice { get; set; }
    public bool IsActive { get; set; }
    public int TotalCopies { get; set; }
    public int AvailableCopies { get; set; }
    public int BorrowedCopies { get; set; }
}
