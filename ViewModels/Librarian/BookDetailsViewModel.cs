namespace Library_Management_System.ViewModels.Librarian;

public sealed class BookDetailsViewModel
{
    public int BookId { get; set; }
    public string ISBN { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? AuthorNames { get; set; }
    public string? Category { get; set; }
    public string? Publisher { get; set; }
    public string? Subtitle { get; set; }
    public string? Edition { get; set; }
    public short? PublicationYear { get; set; }
    public string? Description { get; set; }
    public string? Language { get; set; }
    public decimal CurrentPrice { get; set; }
    public bool IsActive { get; set; }
    public int TotalCopies { get; set; }
    public int AvailableCopies { get; set; }
    public int BorrowedCopies { get; set; }
}
