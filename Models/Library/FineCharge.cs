using System;
using System.Collections.Generic;

namespace Library_Management_System.Models.Library;

public partial class FineCharge
{
    public int FineChargeId { get; set; }

    public int FineId { get; set; }

    public int BorrowingId { get; set; }

    public decimal BookPriceSnapshot { get; set; }

    public decimal FineRateSnapshot { get; set; }

    public long CompletedOverdueHours { get; set; }

    public decimal ChargeAmount { get; set; }

    public DateTime CalculatedAtUtc { get; set; }

    public virtual Borrowing Borrowing { get; set; } = null!;

    public virtual Fine Fine { get; set; } = null!;
}
