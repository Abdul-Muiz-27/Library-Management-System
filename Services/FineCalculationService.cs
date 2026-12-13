using Library_Management_System.Models.Library;

namespace Library_Management_System.Services;

public sealed record FineCalculationResult(
    bool Succeeded,
    long CompletedOverdueHours,
    decimal ChargeAmount,
    string? ErrorMessage = null);

public sealed class FineCalculationService
{
    private const decimal MaximumDecimal28Scale2 = 99999999999999999999999999.99m;

    public FineCalculationResult Calculate(Borrowing borrowing, DateTime returnedAtUtc)
    {
        var dueAtUtc = DateTime.SpecifyKind(borrowing.DueAtUtc, DateTimeKind.Utc);
        var returnUtc = DateTime.SpecifyKind(returnedAtUtc, DateTimeKind.Utc);
        var overdueTicks = returnUtc.Ticks - dueAtUtc.Ticks;
        if (overdueTicks <= 0)
        {
            return new FineCalculationResult(true, 0, 0m);
        }

        // Dividing positive ticks gives whole completed hours without floating-point conversion.
        var completedHours = overdueTicks / TimeSpan.TicksPerHour;
        if (completedHours == 0)
        {
            return new FineCalculationResult(true, 0, 0m);
        }

        decimal rawFine;
        try
        {
            rawFine = checked(checked(borrowing.BookPriceSnapshot * borrowing.FineRateSnapshot) * completedHours);
        }
        catch (OverflowException)
        {
            return new FineCalculationResult(false, completedHours, 0m,
                "The calculated fine exceeds the supported monetary range. The return was not saved.");
        }

        var chargeAmount = decimal.Round(rawFine, 2, MidpointRounding.AwayFromZero);
        if (chargeAmount > MaximumDecimal28Scale2)
        {
            return new FineCalculationResult(false, completedHours, 0m,
                "The calculated fine exceeds the supported monetary range. The return was not saved.");
        }

        return new FineCalculationResult(true, completedHours, chargeAmount);
    }
}
