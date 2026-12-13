using System;
using System.Collections.Generic;

namespace Library_Management_System.Models.Library;

public partial class BookCopy
{
    public int BookCopyId { get; set; }

    public int BookId { get; set; }

    public string AccessionNumber { get; set; } = null!;

    public string Status { get; set; } = null!;

    public DateTime CreatedAtUtc { get; set; }

    public byte[] RowVersion { get; set; } = null!;

    public virtual Book Book { get; set; } = null!;

    public virtual ICollection<Borrowing> Borrowings { get; set; } = new List<Borrowing>();

    public virtual ICollection<Fine> Fines { get; set; } = new List<Fine>();
}
