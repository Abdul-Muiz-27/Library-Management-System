using System;
using System.Collections.Generic;

namespace Library_Management_System.Models.Library;

public partial class Book
{
    public int BookId { get; set; }

    public string ISBN { get; set; } = null!;

    public string Title { get; set; } = null!;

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

    public virtual ICollection<BookCopy> BookCopies { get; set; } = new List<BookCopy>();
}
