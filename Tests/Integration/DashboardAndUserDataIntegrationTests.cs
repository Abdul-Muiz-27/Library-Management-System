using System.Security.Claims;
using Library_Management_System.Controllers;
using Library_Management_System.ViewModels.Admin;
using Library_Management_System.ViewModels.User;
using Library_Management_System.Security;
using Library_Management_System.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Tests.Integration;

public sealed class DashboardAndUserDataIntegrationTests
{
    [SqlServerFact]
    public async Task AdminDashboard_HandlesEmptyLibraryTables()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        _ = await scope.CreateUserAsync(ApplicationRoles.Admin);

        var result = Assert.IsType<ViewResult>(await new AdminController(scope.IdentityDb, scope.LibraryDb).Index());
        var model = Assert.IsType<AdminDashboardViewModel>(result.Model);

        Assert.Equal(1, model.TotalAccounts);
        Assert.Equal(0, model.ActiveBookTitles);
        Assert.Equal(0, model.TotalPhysicalCopies);
        Assert.Equal(0, model.ActiveBorrowings);
        Assert.Equal(0, model.TotalFineAccounts);
        Assert.Equal(0m, model.UnpaidFineBalance);
        Assert.Empty(model.RecentAuditActivity);
    }

    [SqlServerFact]
    public async Task UserController_OnlyReturnsThatUsersBorrowingsAndFineCharges()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var otherBorrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var activeCopy = await scope.CreateCopyAsync();
        var otherCopy = await scope.CreateCopyAsync();
        var returnedFineCopy = await scope.CreateCopyAsync();
        var otherFineCopy = await scope.CreateCopyAsync();
        await scope.CreateActiveBorrowingAsync(borrower, librarian, activeCopy, DateTime.UtcNow.AddDays(1));
        await scope.CreateActiveBorrowingAsync(otherBorrower, librarian, otherCopy, DateTime.UtcNow.AddHours(-1));
        var oldLoan = await scope.CreateOverdueBorrowingAsync(borrower, librarian, returnedFineCopy);
        Assert.True((await SqlServerTestScope.ReturnInNewSessionAsync(
            scope.ConnectionString, oldLoan.BorrowingId, librarian.Id, librarian.UserName!)).Succeeded);
        var markedBook = await scope.LibraryDb.Books.SingleAsync(book => book.BookId == returnedFineCopy.BookId);
        markedBook.AuthorNames = "AuthorMarker";
        await scope.LibraryDb.SaveChangesAsync();
        scope.LibraryDb.Fines.Add(new Models.Library.Fine
        {
            BorrowerUserId = otherBorrower.Id,
            BookCopyId = otherFineCopy.BookCopyId,
            OutstandingAmount = 0m,
            Status = "Paid",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });
        await scope.LibraryDb.SaveChangesAsync();

        await using var libraryDb = scope.CreateLibraryContext();
        var controller = new UserController(libraryDb, scope.UserManager);
        controller.ControllerContext = UserContext(borrower.Id);

        var dashboard = Assert.IsType<ViewResult>(await controller.Index());
        var dashboardModel = Assert.IsType<UserDashboardViewModel>(dashboard.Model);
        Assert.Single(dashboardModel.ActiveBorrowings);
        Assert.Equal(1, dashboardModel.ReturnedBorrowingCount);
        Assert.Equal(1, dashboardModel.FineAccountCount);
        Assert.False(dashboardModel.ActiveBorrowings[0].IsOverdue);

        var otherController = new UserController(libraryDb, scope.UserManager);
        otherController.ControllerContext = UserContext(otherBorrower.Id);
        var otherDashboard = Assert.IsType<UserDashboardViewModel>(
            Assert.IsType<ViewResult>(await otherController.Index()).Model);
        Assert.Single(otherDashboard.ActiveBorrowings);
        Assert.True(otherDashboard.ActiveBorrowings[0].IsOverdue);
        Assert.Contains("Overdue", otherDashboard.ActiveBorrowings[0].TimeStatusText!, StringComparison.OrdinalIgnoreCase);

        var fines = Assert.IsType<ViewResult>(await controller.Fines());
        var finesModel = Assert.IsType<UserFineListViewModel>(fines.Model);
        var fine = Assert.Single(finesModel.Fines);
        Assert.Equal("Unpaid", fine.Status);
        Assert.Single(fine.Charges);
        Assert.Equal(oldLoan.BookCopyId, (await libraryDb.FineCharges.AsNoTracking()
            .Where(charge => charge.BorrowingId == oldLoan.BorrowingId)
            .Select(charge => charge.Fine.BookCopyId).SingleAsync()));

        var catalog = Assert.IsType<ViewResult>(await controller.Catalog("AuthorMarker"));
        var catalogModel = Assert.IsType<BookCatalogViewModel>(catalog.Model);
        var foundBook = Assert.Single(catalogModel.Books);
        Assert.Equal(1, foundBook.AvailableCopies);
    }

    [SqlServerFact]
    public async Task AdminDashboard_ComputesStatisticsFromCorrectTablesAndOrdersPakistanTimeAudit()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var admin = await scope.CreateUserAsync(ApplicationRoles.Admin);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var activeUser = await scope.CreateUserAsync(ApplicationRoles.User);
        var inactiveUser = await scope.CreateUserAsync(ApplicationRoles.User, active: false);
        var availableCopy = await scope.CreateCopyAsync();
        var borrowedCopy = await scope.CreateCopyAsync();
        await scope.CreateActiveBorrowingAsync(activeUser, librarian, borrowedCopy, DateTime.UtcNow.AddHours(-1));
        scope.LibraryDb.Fines.AddRange(
            new Models.Library.Fine
            {
                BorrowerUserId = activeUser.Id,
                BookCopyId = availableCopy.BookCopyId,
                OutstandingAmount = 7.25m,
                Status = "Unpaid",
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            },
            new Models.Library.Fine
            {
                BorrowerUserId = inactiveUser.Id,
                BookCopyId = borrowedCopy.BookCopyId,
                OutstandingAmount = 0m,
                Status = "Paid",
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
        var olderAuditTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var newerAuditTime = olderAuditTime.AddHours(1);
        scope.LibraryDb.AuditLogs.AddRange(
            new Models.Library.AuditLog
            {
                ActorUserId = librarian.Id,
                ActorNameSnapshot = "Test Librarian",
                ActionType = "BookIssued",
                EntityName = "Borrowing",
                AffectedRecordId = "older",
                OccurredAtUtc = olderAuditTime
            },
            new Models.Library.AuditLog
            {
                ActorUserId = admin.Id,
                ActorNameSnapshot = "Test Admin",
                ActionType = "BookReturned",
                EntityName = "Borrowing",
                AffectedRecordId = "newer",
                OccurredAtUtc = newerAuditTime
            });
        await scope.LibraryDb.SaveChangesAsync();

        var controller = new AdminController(scope.IdentityDb, scope.LibraryDb);
        var result = Assert.IsType<ViewResult>(await controller.Index());
        var model = Assert.IsType<AdminDashboardViewModel>(result.Model);
        Assert.Equal(4, model.TotalAccounts);
        Assert.Equal(3, model.ActiveAccounts);
        Assert.Equal(1, model.DeactivatedAccounts);
        Assert.Equal(1, model.AdminAccounts);
        Assert.Equal(1, model.LibrarianAccounts);
        Assert.Equal(2, model.UserAccounts);
        Assert.Equal(2, model.ActiveBookTitles);
        Assert.Equal(2, model.TotalPhysicalCopies);
        Assert.Equal(1, model.AvailableCopies);
        Assert.Equal(1, model.BorrowedCopies);
        Assert.Equal(1, model.ActiveBorrowings);
        Assert.Equal(1, model.OverdueActiveBorrowings);
        Assert.Equal(2, model.TotalFineAccounts);
        Assert.Equal(1, model.PaidFineAccounts);
        Assert.Equal(1, model.UnpaidFineAccounts);
        Assert.Equal(7.25m, model.UnpaidFineBalance);
        Assert.Equal("newer", model.RecentAuditActivity[0].RecordIdentifier);
        Assert.Equal(PakistanTimeZone.ConvertUtc(newerAuditTime), model.RecentAuditActivity[0].OccurredAtPakistan);
    }

    private static ControllerContext UserContext(string userId) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId)], "integration-test"))
        }
    };
}
