using System;
using System.Collections.Generic;

namespace Library_Management_System.Models.Library;

public partial class Borrowing
{
    public int BorrowingId { get; set; }

    public string BorrowerUserId { get; set; } = null!;

    public int BookCopyId { get; set; }

    public string IssuedByUserId { get; set; } = null!;

    public string? ReceivedByUserId { get; set; }

    public DateTime IssuedAtUtc { get; set; }

    public DateTime DueAtUtc { get; set; }

    public DateTime? ReturnedAtUtc { get; set; }

    public decimal BookPriceSnapshot { get; set; }

    public decimal FineRateSnapshot { get; set; }

    public string Status { get; set; } = null!;

    public byte[] RowVersion { get; set; } = null!;

    public virtual BookCopy BookCopy { get; set; } = null!;

    public virtual FineCharge? FineCharge { get; set; }
}
