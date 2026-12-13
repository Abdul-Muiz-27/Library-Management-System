using System.Data;
using System.Text.Json;
using Library_Management_System.Models;
using Library_Management_System.Models.Identity;
using Library_Management_System.Models.Library;
using Library_Management_System.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Services;

public sealed record IssueEligibilityResult(
    bool UserExists,
    string? UserName,
    string? Email,
    bool IsActive,
    bool HasUserRole,
    int ActiveBorrowingCount,
    IReadOnlyList<string> Messages)
{
    public bool CanBorrow => UserExists && Messages.Count == 0;
}

public sealed record BorrowingOperationResult(
    bool Succeeded,
    int? BorrowingId = null,
    string? ErrorMessage = null,
    long? CompletedOverdueHours = null,
    decimal? NewChargeAmount = null,
    string? FineStatus = null,
    decimal? OutstandingAmount = null);

public sealed class BorrowingService(
    LibraryDbContext libraryDb,
    ApplicationIdentityDbContext identityDb,
    UserManager<ApplicationUser> userManager,
    FineCalculationService fineCalculationService)
{
    private const decimal FineRate = 0.0005m;
    private const decimal MaximumDecimal28Scale2 = 99999999999999999999999999.99m;

    public async Task<IssueEligibilityResult> CheckEligibilityAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return new IssueEligibilityResult(false, null, null, false, false, 0,
                ["The selected account could not be found."]);
        }

        var nowUtc = DateTime.UtcNow;
        var hasUserRole = await userManager.IsInRoleAsync(user, ApplicationRoles.User);
        var activeCount = await libraryDb.Borrowings.CountAsync(borrowing =>
            borrowing.BorrowerUserId == user.Id && borrowing.Status == "Active", cancellationToken);
        var hasOverdueBorrowing = await libraryDb.Borrowings.AnyAsync(borrowing =>
            borrowing.BorrowerUserId == user.Id
            && borrowing.Status == "Active"
            && borrowing.DueAtUtc < nowUtc, cancellationToken);
        var hasUnpaidFine = await libraryDb.Fines.AnyAsync(fine =>
            fine.BorrowerUserId == user.Id
            && fine.Status == "Unpaid"
            && fine.OutstandingAmount > 0m, cancellationToken);

        return MakeEligibility(user, hasUserRole, activeCount, hasOverdueBorrowing, hasUnpaidFine);
    }

    public async Task<BorrowingOperationResult> IssueAsync(
        string borrowerUserId,
        int bookCopyId,
        string librarianUserId,
        string librarianName,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await AccountDataTransaction.BeginAsync(identityDb, libraryDb, cancellationToken);

        // This row is the database-wide serialization point for all issue/return eligibility
        // changes for this borrower, including requests handled by different app instances.
        var borrower = await LockUserAsync(borrowerUserId, cancellationToken);
        if (borrower is null)
        {
            return Failure("The selected account could not be found.");
        }

        var hasUserRole = await userManager.IsInRoleAsync(borrower, ApplicationRoles.User);
        var copy = await libraryDb.BookCopies
            .FromSqlInterpolated($"SELECT * FROM dbo.BookCopy WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [BookCopyId] = {bookCopyId}")
            .SingleOrDefaultAsync(cancellationToken);
        if (copy is null)
        {
            return Failure("The selected physical copy could not be found.");
        }

        var book = await libraryDb.Books
            .FromSqlInterpolated($"SELECT * FROM dbo.Book WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [BookId] = {copy.BookId}")
            .SingleOrDefaultAsync(cancellationToken);
        if (book is null || !book.IsActive)
        {
            return Failure("The selected book is inactive or no longer available for borrowing.");
        }

        if (!string.Equals(copy.Status, "Available", StringComparison.Ordinal))
        {
            return Failure("The selected physical copy is no longer available.");
        }

        // This timestamp defines the issue instant and is also the reference point for checking
        // any other active loan's deadline, so the server time and stored issue time agree.
        var issuedAtUtc = DateTime.UtcNow;
        var activeCount = await libraryDb.Borrowings.CountAsync(borrowing =>
            borrowing.BorrowerUserId == borrower.Id && borrowing.Status == "Active", cancellationToken);
        var hasOverdueBorrowing = await libraryDb.Borrowings.AnyAsync(borrowing =>
            borrowing.BorrowerUserId == borrower.Id
            && borrowing.Status == "Active"
            && borrowing.DueAtUtc < issuedAtUtc, cancellationToken);
        var hasUnpaidFine = await libraryDb.Fines.AnyAsync(fine =>
            fine.BorrowerUserId == borrower.Id
            && fine.Status == "Unpaid"
            && fine.OutstandingAmount > 0m, cancellationToken);
        var eligibility = MakeEligibility(borrower, hasUserRole, activeCount, hasOverdueBorrowing, hasUnpaidFine);
        if (!eligibility.CanBorrow)
        {
            return Failure(string.Join(" ", eligibility.Messages));
        }

        if (await libraryDb.Borrowings.AnyAsync(borrowing =>
                borrowing.BookCopyId == copy.BookCopyId && borrowing.Status == "Active", cancellationToken))
        {
            return Failure("The selected physical copy already has an active borrowing.");
        }

        var borrowingRecord = new Borrowing
        {
            BorrowerUserId = borrower.Id,
            BookCopyId = copy.BookCopyId,
            IssuedByUserId = librarianUserId,
            ReceivedByUserId = null,
            IssuedAtUtc = issuedAtUtc,
            DueAtUtc = issuedAtUtc.AddDays(14),
            ReturnedAtUtc = null,
            BookPriceSnapshot = book.CurrentPrice,
            FineRateSnapshot = FineRate,
            Status = "Active"
        };

        libraryDb.Borrowings.Add(borrowingRecord);
        copy.Status = "Borrowed";
        try
        {
            await libraryDb.SaveChangesAsync(cancellationToken);
            libraryDb.AuditLogs.Add(new AuditLog
            {
                ActorUserId = librarianUserId,
                ActorNameSnapshot = librarianName,
                ActionType = "BookIssued",
                EntityName = "Borrowing",
                AffectedRecordId = borrowingRecord.BorrowingId.ToString(),
                OccurredAtUtc = issuedAtUtc,
                DetailsJson = JsonSerializer.Serialize(new
                {
                    borrowerUserId = borrower.Id,
                    bookCopyId = copy.BookCopyId,
                    accessionNumber = copy.AccessionNumber,
                    bookTitle = book.Title,
                    bookPriceSnapshot = book.CurrentPrice,
                    issuedAtUtc,
                    dueAtUtc = borrowingRecord.DueAtUtc
                })
            });
            await libraryDb.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure("The copy or borrowing eligibility changed during this request. Refresh and try again.");
        }

        return new BorrowingOperationResult(true, borrowingRecord.BorrowingId);
    }

    public async Task<BorrowingOperationResult> ReturnAsync(
        int borrowingId,
        string librarianUserId,
        string librarianName,
        CancellationToken cancellationToken = default)
    {
        // Borrower and copy IDs are immutable in this workflow. This unlocked preflight obtains
        // the borrower serialization key before any transaction locks are taken.
        var key = await libraryDb.Borrowings.AsNoTracking()
            .Where(borrowing => borrowing.BorrowingId == borrowingId)
            .Select(borrowing => new { borrowing.BorrowerUserId, borrowing.BookCopyId })
            .SingleOrDefaultAsync(cancellationToken);
        if (key is null)
        {
            return Failure("The borrowing record could not be found.");
        }

        await using var transaction = await AccountDataTransaction.BeginAsync(identityDb, libraryDb, cancellationToken);
        var borrower = await LockUserAsync(key.BorrowerUserId, cancellationToken);
        if (borrower is null)
        {
            return Failure("The borrower account could not be found.");
        }

        var copy = await libraryDb.BookCopies
            .FromSqlInterpolated($"SELECT * FROM dbo.BookCopy WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [BookCopyId] = {key.BookCopyId}")
            .SingleOrDefaultAsync(cancellationToken);
        if (copy is null)
        {
            return Failure("The physical copy could not be found.");
        }

        // Keep the lock order consistent with issue and copy deletion: borrower, copy,
        // then borrowing. This avoids holding a borrowing lock while waiting for the copy.
        var borrowing = await libraryDb.Borrowings
            .FromSqlInterpolated($"SELECT * FROM dbo.Borrowing WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [BorrowingId] = {borrowingId}")
            .SingleOrDefaultAsync(cancellationToken);
        if (borrowing is null)
        {
            return Failure("The borrowing record could not be found.");
        }

        if (!string.Equals(borrowing.Status, "Active", StringComparison.Ordinal))
        {
            return Failure("Only an active borrowing can be returned. This record has already been returned.");
        }

        if (borrowing.BorrowerUserId != key.BorrowerUserId || borrowing.BookCopyId != key.BookCopyId)
        {
            return Failure("The borrowing changed while the return was being processed. Refresh and try again.");
        }

        if (!string.Equals(copy.Status, "Borrowed", StringComparison.Ordinal))
        {
            return Failure("The physical copy is not currently marked Borrowed. No return changes were saved.");
        }

        var returnedAtUtc = DateTime.UtcNow;
        var calculation = fineCalculationService.Calculate(borrowing, returnedAtUtc);
        if (!calculation.Succeeded)
        {
            return Failure(calculation.ErrorMessage ?? "The fine could not be calculated.");
        }

        Fine? fineAccount = null;
        if (calculation.ChargeAmount > 0m)
        {
            fineAccount = await libraryDb.Fines
                .FromSqlInterpolated($"SELECT * FROM dbo.Fine WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [BorrowerUserId] = {borrowing.BorrowerUserId} AND [BookCopyId] = {borrowing.BookCopyId}")
                .SingleOrDefaultAsync(cancellationToken);

            decimal newBalance;
            try
            {
                newBalance = checked((fineAccount?.OutstandingAmount ?? 0m) + calculation.ChargeAmount);
            }
            catch (OverflowException)
            {
                return Failure("The fine balance exceeds the supported monetary range. The return was not saved.");
            }

            if (newBalance > MaximumDecimal28Scale2)
            {
                return Failure("The fine balance exceeds the supported monetary range. The return was not saved.");
            }

            if (fineAccount is null)
            {
                fineAccount = new Fine
                {
                    BorrowerUserId = borrowing.BorrowerUserId,
                    BookCopyId = borrowing.BookCopyId,
                    OutstandingAmount = calculation.ChargeAmount,
                    Status = "Unpaid",
                    CreatedAtUtc = returnedAtUtc,
                    UpdatedAtUtc = returnedAtUtc
                };
                libraryDb.Fines.Add(fineAccount);
            }
            else
            {
                fineAccount.OutstandingAmount = newBalance;
                fineAccount.Status = "Unpaid";
                fineAccount.UpdatedAtUtc = returnedAtUtc;
            }
        }

        borrowing.ReceivedByUserId = librarianUserId;
        borrowing.ReturnedAtUtc = returnedAtUtc;
        borrowing.Status = "Returned";
        copy.Status = "Available";

        // Save the fine first if new so its generated FineId can be used by FineCharge.
        try
        {
            await libraryDb.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure("The return or fine record changed during this request. Refresh and try again.");
        }

        if (calculation.ChargeAmount > 0m)
        {
            libraryDb.FineCharges.Add(new FineCharge
            {
                FineId = fineAccount!.FineId,
                BorrowingId = borrowing.BorrowingId,
                BookPriceSnapshot = borrowing.BookPriceSnapshot,
                FineRateSnapshot = borrowing.FineRateSnapshot,
                CompletedOverdueHours = calculation.CompletedOverdueHours,
                ChargeAmount = calculation.ChargeAmount,
                CalculatedAtUtc = returnedAtUtc
            });
        }

        libraryDb.AuditLogs.Add(new AuditLog
        {
            ActorUserId = librarianUserId,
            ActorNameSnapshot = librarianName,
            ActionType = "BookReturned",
            EntityName = "Borrowing",
            AffectedRecordId = borrowing.BorrowingId.ToString(),
            OccurredAtUtc = returnedAtUtc,
            DetailsJson = JsonSerializer.Serialize(new
            {
                borrowerUserId = borrowing.BorrowerUserId,
                borrowing.BookCopyId,
                accessionNumber = copy.AccessionNumber,
                borrowing.IssuedAtUtc,
                borrowing.DueAtUtc,
                returnedAtUtc,
                completedOverdueHours = calculation.CompletedOverdueHours,
                newChargeAmount = calculation.ChargeAmount,
                fineId = fineAccount?.FineId
            })
        });

        try
        {
            await libraryDb.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure("The return or fine record changed during this request. Refresh and try again.");
        }

        return new BorrowingOperationResult(
            true,
            borrowing.BorrowingId,
            CompletedOverdueHours: calculation.CompletedOverdueHours,
            NewChargeAmount: calculation.ChargeAmount,
            FineStatus: fineAccount?.Status,
            OutstandingAmount: fineAccount?.OutstandingAmount);
    }

    private async Task<ApplicationUser?> LockUserAsync(string userId, CancellationToken cancellationToken)
    {
        return await identityDb.Users
            .FromSqlInterpolated($"SELECT * FROM dbo.AspNetUsers WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [Id] = {userId}")
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static IssueEligibilityResult MakeEligibility(
        ApplicationUser user,
        bool hasUserRole,
        int activeCount,
        bool hasOverdueBorrowing,
        bool hasUnpaidFine)
    {
        var messages = new List<string>();
        if (!user.IsActive) messages.Add("This account is inactive and cannot borrow.");
        if (!hasUserRole) messages.Add("Only accounts assigned the User role may borrow books.");
        if (activeCount >= 3) messages.Add("This User already has three active borrowings.");
        if (hasOverdueBorrowing) messages.Add("This User has an overdue active borrowing.");
        if (hasUnpaidFine) messages.Add("This User has an unpaid fine with an outstanding balance.");

        return new IssueEligibilityResult(true, user.UserName, user.Email, user.IsActive,
            hasUserRole, activeCount, messages);
    }

    private static BorrowingOperationResult Failure(string message) => new(false, ErrorMessage: message);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
