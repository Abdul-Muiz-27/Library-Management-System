using Library_Management_System.Models.Identity;
using Library_Management_System.Models.Library;
using Library_Management_System.Security;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Tests.Integration;

public sealed class BorrowingAndFineIntegrationTests
{
    [SqlServerFact]
    public async Task IssueAsync_PersistsFourteenDayBorrowingSnapshotsAndAudit()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var copy = await scope.CreateCopyAsync(125.50m);

        var result = await SqlServerTestScope.IssueInNewSessionAsync(
            scope.ConnectionString, borrower.Id, copy.BookCopyId, librarian.Id, librarian.UserName!);

        Assert.True(result.Succeeded, result.ErrorMessage);
        await using var libraryDb = scope.CreateLibraryContext();
        var borrowing = await libraryDb.Borrowings.AsNoTracking()
            .SingleAsync(item => item.BorrowingId == result.BorrowingId);
        Assert.Equal("Active", borrowing.Status);
        Assert.Equal(TimeSpan.FromDays(14), borrowing.DueAtUtc - borrowing.IssuedAtUtc);
        Assert.Equal(125.50m, borrowing.BookPriceSnapshot);
        Assert.Equal(0.0005m, borrowing.FineRateSnapshot);
        Assert.Equal("Borrowed", await libraryDb.BookCopies.AsNoTracking()
            .Where(item => item.BookCopyId == copy.BookCopyId).Select(item => item.Status).SingleAsync());
        Assert.True(await libraryDb.AuditLogs.AnyAsync(audit =>
            audit.ActionType == "BookIssued" && audit.AffectedRecordId == result.BorrowingId!.Value.ToString()));

        var book = await libraryDb.Books.SingleAsync(item => item.BookId == copy.BookId);
        book.CurrentPrice = 999m;
        await libraryDb.SaveChangesAsync();
        Assert.Equal(125.50m, (await libraryDb.Borrowings.AsNoTracking()
            .SingleAsync(item => item.BorrowingId == result.BorrowingId)).BookPriceSnapshot);
    }

    [SqlServerFact]
    public async Task IssueAsync_RejectsInactiveNonUserOverdueAndUnpaidBorrowers()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var inactive = await scope.CreateUserAsync(ApplicationRoles.User, active: false);
        var inactiveResult = await SqlServerTestScope.IssueInNewSessionAsync(scope.ConnectionString,
            inactive.Id, (await scope.CreateCopyAsync()).BookCopyId, librarian.Id, librarian.UserName!);
        Assert.False(inactiveResult.Succeeded);

        var admin = await scope.CreateUserAsync(ApplicationRoles.Admin);
        var nonUserResult = await SqlServerTestScope.IssueInNewSessionAsync(scope.ConnectionString,
            admin.Id, (await scope.CreateCopyAsync()).BookCopyId, librarian.Id, librarian.UserName!);
        Assert.False(nonUserResult.Succeeded);

        var overdueUser = await scope.CreateUserAsync(ApplicationRoles.User);
        var overdueCopy = await scope.CreateCopyAsync();
        await scope.CreateOverdueBorrowingAsync(overdueUser, librarian, overdueCopy);
        var overdueResult = await SqlServerTestScope.IssueInNewSessionAsync(scope.ConnectionString,
            overdueUser.Id, (await scope.CreateCopyAsync()).BookCopyId, librarian.Id, librarian.UserName!);
        Assert.False(overdueResult.Succeeded);
        Assert.Contains("overdue", overdueResult.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        var finedUser = await scope.CreateUserAsync(ApplicationRoles.User);
        var finedCopy = await scope.CreateCopyAsync();
        scope.LibraryDb.Fines.Add(new Fine
        {
            BorrowerUserId = finedUser.Id,
            BookCopyId = finedCopy.BookCopyId,
            OutstandingAmount = 1m,
            Status = "Unpaid",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });
        await scope.LibraryDb.SaveChangesAsync();
        var fineResult = await SqlServerTestScope.IssueInNewSessionAsync(scope.ConnectionString,
            finedUser.Id, (await scope.CreateCopyAsync()).BookCopyId, librarian.Id, librarian.UserName!);
        Assert.False(fineResult.Succeeded);
        Assert.Contains("unpaid fine", fineResult.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [SqlServerFact]
    public async Task IssueAsync_EnforcesThreeActiveBorrowingLimit()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        for (var index = 0; index < 3; index++)
        {
            var copy = await scope.CreateCopyAsync();
            await scope.CreateActiveBorrowingAsync(borrower, librarian, copy, DateTime.UtcNow.AddDays(1));
        }

        var result = await SqlServerTestScope.IssueInNewSessionAsync(scope.ConnectionString,
            borrower.Id, (await scope.CreateCopyAsync()).BookCopyId, librarian.Id, librarian.UserName!);

        Assert.False(result.Succeeded);
        Assert.Contains("three active", result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [SqlServerFact]
    public async Task ReturnAsync_UpdatesStatesAndCreatesFineChargeAndAudit()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var copy = await scope.CreateCopyAsync(100m);
        var borrowing = await scope.CreateOverdueBorrowingAsync(borrower, librarian, copy, overdueHours: 2);

        var result = await SqlServerTestScope.ReturnInNewSessionAsync(
            scope.ConnectionString, borrowing.BorrowingId, librarian.Id, librarian.UserName!);

        Assert.True(result.Succeeded, result.ErrorMessage);
        await using var libraryDb = scope.CreateLibraryContext();
        Assert.Equal("Returned", await libraryDb.Borrowings.AsNoTracking()
            .Where(item => item.BorrowingId == borrowing.BorrowingId).Select(item => item.Status).SingleAsync());
        var returned = await libraryDb.Borrowings.AsNoTracking()
            .SingleAsync(item => item.BorrowingId == borrowing.BorrowingId);
        Assert.Equal(librarian.Id, returned.ReceivedByUserId);
        Assert.NotNull(returned.ReturnedAtUtc);
        Assert.Equal("Available", await libraryDb.BookCopies.AsNoTracking()
            .Where(item => item.BookCopyId == copy.BookCopyId).Select(item => item.Status).SingleAsync());
        var charge = await libraryDb.FineCharges.AsNoTracking().SingleAsync(item => item.BorrowingId == borrowing.BorrowingId);
        Assert.Equal(2, charge.CompletedOverdueHours);
        Assert.Equal(0.10m, charge.ChargeAmount);
        Assert.True(await libraryDb.AuditLogs.AnyAsync(audit =>
            audit.ActionType == "BookReturned" && audit.AffectedRecordId == borrowing.BorrowingId.ToString()));

        var secondReturn = await SqlServerTestScope.ReturnInNewSessionAsync(
            scope.ConnectionString, borrowing.BorrowingId, librarian.Id, librarian.UserName!);
        Assert.False(secondReturn.Succeeded);
    }

    [SqlServerFact]
    public async Task ReturnAsync_ReopensPaidFineAndKeepsCopiesInSeparateAccounts()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var firstCopy = await scope.CreateCopyAsync();
        var secondCopy = await scope.CreateCopyAsync();
        scope.LibraryDb.Fines.Add(new Fine
        {
            BorrowerUserId = borrower.Id,
            BookCopyId = firstCopy.BookCopyId,
            OutstandingAmount = 0m,
            Status = "Paid",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1)
        });
        await scope.LibraryDb.SaveChangesAsync();
        var firstLoan = await scope.CreateOverdueBorrowingAsync(borrower, librarian, firstCopy);
        var secondLoan = await scope.CreateOverdueBorrowingAsync(borrower, librarian, secondCopy);
        Assert.True((await SqlServerTestScope.ReturnInNewSessionAsync(scope.ConnectionString,
            firstLoan.BorrowingId, librarian.Id, librarian.UserName!)).Succeeded);
        Assert.True((await SqlServerTestScope.ReturnInNewSessionAsync(scope.ConnectionString,
            secondLoan.BorrowingId, librarian.Id, librarian.UserName!)).Succeeded);

        await using var libraryDb = scope.CreateLibraryContext();
        var fines = await libraryDb.Fines.AsNoTracking()
            .Where(fine => fine.BorrowerUserId == borrower.Id).OrderBy(fine => fine.BookCopyId).ToListAsync();
        Assert.Equal(2, fines.Count);
        Assert.All(fines, fine => Assert.Equal("Unpaid", fine.Status));
        Assert.Equal(2, await libraryDb.FineCharges.CountAsync(charge =>
            charge.FineId == fines[0].FineId || charge.FineId == fines[1].FineId));
        Assert.Equal(2, fines.Select(fine => fine.BookCopyId).Distinct().Count());
    }

    [SqlServerFact]
    public async Task ReturnAsync_DoesNotCreateFineOrChargeWhenRoundedAmountIsZero()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var copy = await scope.CreateCopyAsync(price: 1m);
        var borrowing = await scope.CreateOverdueBorrowingAsync(borrower, librarian, copy, overdueHours: 1);

        var result = await SqlServerTestScope.ReturnInNewSessionAsync(
            scope.ConnectionString, borrowing.BorrowingId, librarian.Id, librarian.UserName!);

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(0m, result.NewChargeAmount);
        await using var libraryDb = scope.CreateLibraryContext();
        Assert.False(await libraryDb.Fines.AnyAsync(fine => fine.BorrowerUserId == borrower.Id));
        Assert.False(await libraryDb.FineCharges.AnyAsync(charge => charge.BorrowingId == borrowing.BorrowingId));
    }

    [SqlServerFact]
    public async Task MarkPaidAsync_RejectsStaleConfirmationAndAuditsPaymentStateChange()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var copy = await scope.CreateCopyAsync();
        var fine = new Fine
        {
            BorrowerUserId = borrower.Id,
            BookCopyId = copy.BookCopyId,
            OutstandingAmount = 4.25m,
            Status = "Unpaid",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        scope.LibraryDb.Fines.Add(fine);
        await scope.LibraryDb.SaveChangesAsync();
        var service = scope.CreateFineManagementService();
        var staleToken = service.CreateConfirmationToken(fine.FineId, fine.OutstandingAmount, fine.UpdatedAtUtc, null);
        fine.OutstandingAmount = 5m;
        fine.UpdatedAtUtc = DateTime.UtcNow.AddSeconds(1);
        await scope.LibraryDb.SaveChangesAsync();

        var staleResult = await SqlServerTestScope.MarkPaidInNewSessionAsync(scope.ConnectionString,
            fine.FineId, staleToken, librarian.Id, librarian.UserName!, scope.DataProtectionProvider);
        Assert.False(staleResult.Succeeded);
        Assert.True(staleResult.BalanceChanged);

        var currentToken = service.CreateConfirmationToken(fine.FineId, fine.OutstandingAmount, fine.UpdatedAtUtc, null);
        var paidResult = await SqlServerTestScope.MarkPaidInNewSessionAsync(scope.ConnectionString,
            fine.FineId, currentToken, librarian.Id, librarian.UserName!, scope.DataProtectionProvider);
        Assert.True(paidResult.Succeeded, paidResult.ErrorMessage);
        await using var libraryDb = scope.CreateLibraryContext();
        var saved = await libraryDb.Fines.AsNoTracking().SingleAsync(item => item.FineId == fine.FineId);
        Assert.Equal("Paid", saved.Status);
        Assert.Equal(0m, saved.OutstandingAmount);
        Assert.True(await libraryDb.AuditLogs.AnyAsync(audit =>
            audit.ActionType == "FineMarkedPaid" && audit.AffectedRecordId == fine.FineId.ToString()));
    }

    [SqlServerFact]
    public async Task ConcurrentIssues_CannotIssueOneCopyTwice()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var firstBorrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var secondBorrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var copy = await scope.CreateCopyAsync();

        var results = await Task.WhenAll(
            SqlServerTestScope.IssueInNewSessionAsync(scope.ConnectionString, firstBorrower.Id,
                copy.BookCopyId, librarian.Id, librarian.UserName!),
            SqlServerTestScope.IssueInNewSessionAsync(scope.ConnectionString, secondBorrower.Id,
                copy.BookCopyId, librarian.Id, librarian.UserName!));

        Assert.Single(results, result => result.Succeeded);
        Assert.Equal(1, await scope.LibraryDb.Borrowings.CountAsync(item =>
            item.BookCopyId == copy.BookCopyId && item.Status == "Active"));
    }

    [SqlServerFact]
    public async Task ConcurrentIssues_CannotExceedThreeActiveLoansForBorrower()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var copies = new[]
        {
            await scope.CreateCopyAsync(), await scope.CreateCopyAsync(),
            await scope.CreateCopyAsync(), await scope.CreateCopyAsync()
        };

        var results = await Task.WhenAll(copies.Select(copy =>
            SqlServerTestScope.IssueInNewSessionAsync(scope.ConnectionString, borrower.Id,
                copy.BookCopyId, librarian.Id, librarian.UserName!)));

        Assert.Equal(3, results.Count(result => result.Succeeded));
        Assert.Equal(3, await scope.LibraryDb.Borrowings.CountAsync(item =>
            item.BorrowerUserId == borrower.Id && item.Status == "Active"));
    }

    [SqlServerFact]
    public async Task IssueAsync_RollsBackBorrowingAndCopyWhenAuditSaveFails()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var copy = await scope.CreateCopyAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SqlServerTestScope.IssueWithAuditFailureAsync(scope.ConnectionString,
                borrower.Id, copy.BookCopyId, librarian.Id, librarian.UserName!));

        await using var libraryDb = scope.CreateLibraryContext();
        Assert.Equal("Available", await libraryDb.BookCopies.AsNoTracking()
            .Where(item => item.BookCopyId == copy.BookCopyId).Select(item => item.Status).SingleAsync());
        Assert.False(await libraryDb.Borrowings.AnyAsync(item => item.BookCopyId == copy.BookCopyId));
        Assert.False(await libraryDb.AuditLogs.AnyAsync(audit =>
            audit.ActionType == "BookIssued" && audit.ActorUserId == librarian.Id));
    }

    [SqlServerFact]
    public async Task ConcurrentFineChargeAndMarkPaid_DoNotLoseTheNewCharge()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var copy = await scope.CreateCopyAsync(100m);
        var borrowing = await scope.CreateOverdueBorrowingAsync(borrower, librarian, copy, overdueHours: 2);
        var fine = new Fine
        {
            BorrowerUserId = borrower.Id,
            BookCopyId = copy.BookCopyId,
            OutstandingAmount = 1m,
            Status = "Unpaid",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1)
        };
        scope.LibraryDb.Fines.Add(fine);
        await scope.LibraryDb.SaveChangesAsync();
        var token = scope.CreateFineManagementService().CreateConfirmationToken(
            fine.FineId, fine.OutstandingAmount, fine.UpdatedAtUtc, null);

        var returnTask = SqlServerTestScope.ReturnInNewSessionAsync(
            scope.ConnectionString, borrowing.BorrowingId, librarian.Id, librarian.UserName!);
        var paidTask = SqlServerTestScope.MarkPaidInNewSessionAsync(
            scope.ConnectionString, fine.FineId, token, librarian.Id, librarian.UserName!, scope.DataProtectionProvider);
        await Task.WhenAll(returnTask, paidTask);
        var returned = await returnTask;
        var paid = await paidTask;

        Assert.True(returned.Succeeded, returned.ErrorMessage);
        Assert.True(paid.Succeeded || paid.BalanceChanged, paid.ErrorMessage);
        await using var libraryDb = scope.CreateLibraryContext();
        var savedFine = await libraryDb.Fines.AsNoTracking().SingleAsync(item => item.FineId == fine.FineId);
        var charge = await libraryDb.FineCharges.AsNoTracking().SingleAsync(item => item.BorrowingId == borrowing.BorrowingId);
        Assert.Equal("Unpaid", savedFine.Status);
        Assert.Equal(1.10m, savedFine.OutstandingAmount);
        Assert.Equal(0.10m, charge.ChargeAmount);
    }
}
