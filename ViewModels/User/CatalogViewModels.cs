namespace Library_Management_System.ViewModels.User;

public sealed class BookCatalogViewModel
{
    public string? Search { get; set; }
    public IReadOnlyList<CatalogBookItemViewModel> Books { get; set; } = [];
}

public sealed class CatalogBookItemViewModel
{
    public int BookId { get; set; }
    public string ISBN { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? AuthorNames { get; set; }
    public string? Category { get; set; }
    public string? Publisher { get; set; }
    public short? PublicationYear { get; set; }
    public int TotalCopies { get; set; }
    public int AvailableCopies { get; set; }
}

public sealed class CatalogBookDetailsViewModel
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
    public int TotalCopies { get; set; }
    public int AvailableCopies { get; set; }
}
