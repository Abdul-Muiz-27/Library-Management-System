using Library_Management_System.Models.Library;
using Library_Management_System.Services;

namespace Library_Management_System.Tests.Services;

public sealed class FineCalculationServiceTests
{
    private readonly FineCalculationService _service = new();
    private static readonly DateTime DueAtUtc = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Calculate_OnTimeReturn_ReturnsZero()
    {
        var result = _service.Calculate(CreateBorrowing(), DueAtUtc);

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.CompletedOverdueHours);
        Assert.Equal(0m, result.ChargeAmount);
    }

    [Fact]
    public void Calculate_LessThanOneCompletedHour_ReturnsZero()
    {
        var result = _service.Calculate(CreateBorrowing(), DueAtUtc.AddMinutes(59).AddSeconds(59));

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.CompletedOverdueHours);
        Assert.Equal(0m, result.ChargeAmount);
    }

    [Fact]
    public void Calculate_ExactlyOneOverdueHour_UsesOneCompletedHour()
    {
        var result = _service.Calculate(CreateBorrowing(), DueAtUtc.AddHours(1));

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.CompletedOverdueHours);
        Assert.Equal(0.05m, result.ChargeAmount);
    }

    [Fact]
    public void Calculate_MultipleHoursAndPartialHour_IgnoresPartialHour()
    {
        var result = _service.Calculate(CreateBorrowing(), DueAtUtc.AddHours(3).AddMinutes(59));

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.CompletedOverdueHours);
        Assert.Equal(0.15m, result.ChargeAmount);
    }

    [Fact]
    public void Calculate_UsesBorrowingSnapshots()
    {
        var borrowing = CreateBorrowing(bookPrice: 100m, fineRate: 0.001m);

        var result = _service.Calculate(borrowing, DueAtUtc.AddHours(2));

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.CompletedOverdueHours);
        Assert.Equal(0.20m, result.ChargeAmount);
    }

    [Fact]
    public void Calculate_MidpointRoundsAwayFromZero()
    {
        var borrowing = CreateBorrowing(bookPrice: 10m, fineRate: 0.0005m);

        var result = _service.Calculate(borrowing, DueAtUtc.AddHours(1));

        Assert.True(result.Succeeded);
        Assert.Equal(0.01m, result.ChargeAmount);
    }

    [Fact]
    public void Calculate_AmountThatRoundsToZero_ReturnsZeroAmount()
    {
        var borrowing = CreateBorrowing(bookPrice: 1m, fineRate: 0.0005m);

        var result = _service.Calculate(borrowing, DueAtUtc.AddHours(1));

        Assert.True(result.Succeeded);
        Assert.Equal(0.00m, result.ChargeAmount);
    }

    [Fact]
    public void Calculate_UsesTheReturnTimestampPassedToTheCalculation()
    {
        var recordedReturn = DueAtUtc.AddHours(2);

        var result = _service.Calculate(CreateBorrowing(), recordedReturn);

        Assert.Equal(2, result.CompletedOverdueHours);
        Assert.Equal(0.10m, result.ChargeAmount);
    }

    private static Borrowing CreateBorrowing(decimal bookPrice = 100m, decimal fineRate = 0.0005m) => new()
    {
        DueAtUtc = DueAtUtc,
        BookPriceSnapshot = bookPrice,
        FineRateSnapshot = fineRate
    };
}
