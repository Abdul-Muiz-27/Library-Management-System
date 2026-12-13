namespace Library_Management_System.ViewModels.User;

public sealed class UserFineListViewModel
{
    public IReadOnlyList<UserFineViewModel> Fines { get; set; } = [];
    public string PakistanTimeZoneName { get; set; } = string.Empty;
}

public sealed class UserFineViewModel
{
    public int FineId { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public string AccessionNumber { get; set; } = string.Empty;
    public decimal OutstandingAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAtPakistan { get; set; }
    public IReadOnlyList<UserFineChargeViewModel> Charges { get; set; } = [];
}

public sealed class UserFineChargeViewModel
{
    public decimal BookPriceSnapshot { get; set; }
    public decimal FineRateSnapshot { get; set; }
    public long CompletedOverdueHours { get; set; }
    public decimal ChargeAmount { get; set; }
    public DateTime CalculatedAtPakistan { get; set; }
}
