using System.Security.Cryptography;
using System.Text.Json;
using Library_Management_System.Models;
using Library_Management_System.Models.Library;
using Library_Management_System.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Services;

public sealed record FinePaidResult(
    bool Succeeded,
    string? ErrorMessage = null,
    bool BalanceChanged = false,
    decimal? CurrentBalance = null,
    DateTime? CurrentUpdatedAtUtc = null,
    int? LatestFineChargeId = null);

public sealed class FineManagementService
{
    private readonly LibraryDbContext _libraryDb;
    private readonly ApplicationIdentityDbContext _identityDb;
    private readonly IDataProtector _protector;

    public FineManagementService(
        LibraryDbContext libraryDb,
        ApplicationIdentityDbContext identityDb,
        IDataProtectionProvider dataProtectionProvider)
    {
        _libraryDb = libraryDb;
        _identityDb = identityDb;
        _protector = dataProtectionProvider.CreateProtector("LibraryManagementSystem.FinePaidConfirmation.v1");
    }

    public string CreateConfirmationToken(int fineId, decimal balance, DateTime updatedAtUtc, int? latestFineChargeId)
    {
        var snapshot = new ConfirmationSnapshot(fineId, balance, updatedAtUtc, latestFineChargeId);
        return _protector.Protect(JsonSerializer.Serialize(snapshot));
    }

    public async Task<FinePaidResult> MarkPaidAsync(
        int fineId,
        string confirmationToken,
        string librarianUserId,
        string librarianName,
        CancellationToken cancellationToken = default)
    {
        ConfirmationSnapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<ConfirmationSnapshot>(_protector.Unprotect(confirmationToken));
        }
        catch (CryptographicException)
        {
            return new FinePaidResult(false, "The confirmation is invalid or expired. Review the fine and confirm again.");
        }
        catch (JsonException)
        {
            return new FinePaidResult(false, "The confirmation is invalid. Review the fine and confirm again.");
        }

        if (snapshot is null || snapshot.FineId != fineId)
        {
            return new FinePaidResult(false, "The confirmation is invalid. Review the fine and confirm again.");
        }

        var borrowerUserId = await _libraryDb.Fines.AsNoTracking()
            .Where(fine => fine.FineId == fineId)
            .Select(fine => fine.BorrowerUserId)
            .SingleOrDefaultAsync(cancellationToken);
        if (borrowerUserId is null)
        {
            return new FinePaidResult(false, "The fine account could not be found.");
        }

        await using var transaction = await AccountDataTransaction.BeginAsync(
            _identityDb, _libraryDb, cancellationToken);

        // Same borrower-first lock order as Stage 10 IssueAsync and ReturnAsync.
        var borrower = await _identityDb.Users
            .FromSqlInterpolated($"SELECT * FROM dbo.AspNetUsers WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [Id] = {borrowerUserId}")
            .SingleOrDefaultAsync(cancellationToken);
        if (borrower is null)
        {
            return new FinePaidResult(false, "The borrower account could not be found.");
        }

        var fine = await _libraryDb.Fines
            .FromSqlInterpolated($"SELECT * FROM dbo.Fine WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [FineId] = {fineId}")
            .SingleOrDefaultAsync(cancellationToken);
        if (fine is null || fine.BorrowerUserId != borrowerUserId)
        {
            return new FinePaidResult(false, "The fine account could not be found.");
        }

        var latestFineChargeId = await _libraryDb.FineCharges
            .Where(charge => charge.FineId == fineId)
            .MaxAsync(charge => (int?)charge.FineChargeId, cancellationToken);

        // The protected server token binds the confirmation to the displayed balance and
        // account version. Latest charge ID also detects a later return even if its charge
        // happens to bring the balance back to the same numeric amount.
        if (fine.OutstandingAmount != snapshot.Balance
            || fine.UpdatedAtUtc != snapshot.UpdatedAtUtc
            || latestFineChargeId != snapshot.LatestFineChargeId)
        {
            return new FinePaidResult(
                false,
                "The fine balance changed after the confirmation page was opened. Review the updated balance and confirm again.",
                BalanceChanged: true,
                CurrentBalance: fine.OutstandingAmount,
                CurrentUpdatedAtUtc: fine.UpdatedAtUtc,
                LatestFineChargeId: latestFineChargeId);
        }

        if (fine.Status != "Unpaid" || fine.OutstandingAmount <= 0m)
        {
            return new FinePaidResult(false, "Only an Unpaid fine with a positive balance can be marked Paid.");
        }

        var clearedBalance = fine.OutstandingAmount;
        var nowUtc = DateTime.UtcNow;
        fine.OutstandingAmount = 0m;
        fine.Status = "Paid";
        fine.UpdatedAtUtc = nowUtc;

        _libraryDb.AuditLogs.Add(new AuditLog
        {
            ActorUserId = librarianUserId,
            ActorNameSnapshot = librarianName,
            ActionType = "FineMarkedPaid",
            EntityName = "Fine",
            AffectedRecordId = fine.FineId.ToString(),
            OccurredAtUtc = nowUtc,
            DetailsJson = JsonSerializer.Serialize(new
            {
                fineId = fine.FineId,
                fine.BookCopyId,
                clearedBalance,
                status = "Paid"
            })
        });

        await _libraryDb.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new FinePaidResult(true);
    }

    private sealed record ConfirmationSnapshot(
        int FineId,
        decimal Balance,
        DateTime UpdatedAtUtc,
        int? LatestFineChargeId);
}
