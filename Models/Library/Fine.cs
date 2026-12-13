using System;
using System.Collections.Generic;

namespace Library_Management_System.Models.Library;

public partial class Fine
{
    public int FineId { get; set; }

    public string BorrowerUserId { get; set; } = null!;

    public int BookCopyId { get; set; }

    public decimal OutstandingAmount { get; set; }

    public string Status { get; set; } = null!;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    public virtual BookCopy BookCopy { get; set; } = null!;

    public virtual ICollection<FineCharge> FineCharges { get; set; } = new List<FineCharge>();
}
