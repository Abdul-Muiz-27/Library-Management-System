using Library_Management_System.Models;
using Library_Management_System.Models.Identity;
using Library_Management_System.ViewModels.Librarian;
using Library_Management_System.Security;
using Library_Management_System.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Controllers;

[Authorize(Policy = ApplicationPolicies.LibrarianOnly)]
public sealed class LibrarianBorrowingsController(
    LibraryDbContext libraryDb,
    ApplicationIdentityDbContext identityDb,
    UserManager<ApplicationUser> userManager,
    BorrowingService borrowingService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> IssueBook(string? search)
    {
        var model = new IssueUserSearchViewModel { Search = search };
        var term = search?.Trim();
        if (string.IsNullOrWhiteSpace(term)) return View(model);

        var userRoleId = await identityDb.Roles.AsNoTracking()
            .Where(role => role.Name == ApplicationRoles.User)
            .Select(role => role.Id)
            .SingleOrDefaultAsync();
        if (userRoleId is null) return View(model);

        model.Users = await (
            from user in identityDb.Users.AsNoTracking()
            join userRole in identityDb.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
            where userRole.RoleId == userRoleId
                && ((user.UserName != null && user.UserName.Contains(term))
                    || (user.Email != null && user.Email.Contains(term)))
            orderby user.UserName
            select new IssueUserListItemViewModel
            {
                Id = user.Id,
                UserName = user.UserName ?? string.Empty,
                Email = user.Email,
                IsActive = user.IsActive
            }).Take(50).ToListAsync();

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> SelectIssueUser(string userId, string? copySearch)
    {
        var user = await identityDb.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.Id, user.UserName, user.Email, user.IsActive })
            .SingleOrDefaultAsync();
        if (user is null) return NotFound();

        var eligibility = await borrowingService.CheckEligibilityAsync(userId);
        var model = new SelectIssueUserViewModel
        {
            UserId = user.Id,
            UserName = user.UserName ?? string.Empty,
            Email = user.Email,
            IsActive = user.IsActive,
            ActiveBorrowingCount = eligibility.ActiveBorrowingCount,
            IsEligible = eligibility.CanBorrow,
            EligibilityMessages = eligibility.Messages,
            CopySearch = copySearch,
            AvailableCopies = await FindAvailableCopiesAsync(copySearch)
        };
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> ConfirmIssue(string userId, int bookCopyId)
    {
        var model = await BuildIssueConfirmationAsync(userId, bookCopyId);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmIssue(IssueConfirmationViewModel model)
    {
        if (!ModelState.IsValid)
        {
            var invalidModel = await BuildIssueConfirmationAsync(model.UserId, model.BookCopyId);
            if (invalidModel is null) return NotFound();
            invalidModel.OperationError = "Review the selected User and physical copy before continuing.";
            return View(invalidModel);
        }

        var librarian = await userManager.GetUserAsync(User);
        if (librarian is null) return Unauthorized();

        var result = await borrowingService.IssueAsync(
            model.UserId,
            model.BookCopyId,
            librarian.Id,
            librarian.UserName ?? librarian.Id,
            HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            var rejectedModel = await BuildIssueConfirmationAsync(model.UserId, model.BookCopyId);
            if (rejectedModel is null) return NotFound();
            rejectedModel.OperationError = result.ErrorMessage;
            return View(rejectedModel);
        }

        TempData["Success"] = "The book copy was issued. The borrowing period is 14 days.";
        return RedirectToAction(nameof(Details), new { id = result.BorrowingId });
    }

    [HttpGet]
    public Task<IActionResult> ActiveBorrowings(string? search) => LoadBorrowingsAsync(search, activeOnly: true);

    [HttpGet]
    public Task<IActionResult> SearchBorrowings(string? search) => LoadBorrowingsAsync(search, activeOnly: false);

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var model = await GetBorrowingDetailsAsync(id);
        if (model is null) return NotFound();
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> ReturnConfirmation(int id)
    {
        var model = await GetBorrowingDetailsAsync(id);
        if (model is null) return NotFound();
        if (model.Status != "Active")
        {
            TempData["Error"] = "Only active borrowings can be returned. This record has already been returned.";
            return RedirectToAction(nameof(Details), new { id });
        }
        if (model.CopyStatus != "Borrowed")
        {
            TempData["Error"] = "The physical copy is not marked Borrowed. No return changes were made.";
            return RedirectToAction(nameof(Details), new { id });
        }
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmReturn(int id)
    {
        var librarian = await userManager.GetUserAsync(User);
        if (librarian is null) return Unauthorized();

        var result = await borrowingService.ReturnAsync(
            id,
            librarian.Id,
            librarian.UserName ?? librarian.Id,
            HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.ErrorMessage ?? "The return could not be completed.";
            return RedirectToAction(nameof(Details), new { id });
        }

        return RedirectToAction(nameof(ReturnResult), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> ReturnResult(int id)
    {
        var details = await GetBorrowingDetailsAsync(id);
        if (details is null) return NotFound();
        if (details.Status != "Returned") return RedirectToAction(nameof(Details), new { id });

        return View(new ReturnResultViewModel
        {
            BorrowingId = details.BorrowingId,
            BorrowerName = details.BorrowerName,
            BookTitle = details.BookTitle,
            AccessionNumber = details.AccessionNumber,
            ReturnedAtPakistan = details.ReturnedAtPakistan!.Value,
            CompletedOverdueHours = details.CompletedOverdueHours,
            NewChargeAmount = details.ChargeAmount,
            FineStatus = details.FineStatus,
            OutstandingAmount = details.FineOutstandingAmount,
            PakistanTimeZoneName = details.PakistanTimeZoneName
        });
    }

    private async Task<IReadOnlyList<AvailableCopyViewModel>> FindAvailableCopiesAsync(string? search)
    {
        var copies = libraryDb.BookCopies.AsNoTracking()
            .Where(copy => copy.Status == "Available" && copy.Book.IsActive)
            .Where(copy => !libraryDb.Borrowings.Any(borrowing =>
                borrowing.BookCopyId == copy.BookCopyId && borrowing.Status == "Active"));

        var term = search?.Trim();
        if (!string.IsNullOrWhiteSpace(term))
        {
            copies = copies.Where(copy =>
                copy.AccessionNumber.Contains(term)
                || copy.Book.Title.Contains(term)
                || copy.Book.ISBN.Contains(term));
        }

        return await copies.OrderBy(copy => copy.Book.Title).ThenBy(copy => copy.AccessionNumber)
            .Select(copy => new AvailableCopyViewModel
            {
                BookCopyId = copy.BookCopyId,
                AccessionNumber = copy.AccessionNumber,
                Title = copy.Book.Title,
                ISBN = copy.Book.ISBN,
                CurrentPrice = copy.Book.CurrentPrice
            })
            .Take(100)
            .ToListAsync();
    }

    private async Task<IssueConfirmationViewModel?> BuildIssueConfirmationAsync(string userId, int bookCopyId)
    {
        var user = await identityDb.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.Id, user.UserName, user.Email })
            .SingleOrDefaultAsync();
        if (user is null) return null;

        var eligibility = await borrowingService.CheckEligibilityAsync(userId);
        var copy = await libraryDb.BookCopies.AsNoTracking()
            .Where(copy => copy.BookCopyId == bookCopyId)
            .Select(copy => new
            {
                copy.BookCopyId,
                copy.Status,
                copy.AccessionNumber,
                copy.Book.ISBN,
                copy.Book.Title,
                copy.Book.CurrentPrice,
                copy.Book.IsActive,
                HasActiveBorrowing = copy.Borrowings.Any(borrowing => borrowing.Status == "Active")
            })
            .SingleOrDefaultAsync();

        var messages = eligibility.Messages.ToList();
        var copyIsAvailable = copy is not null
            && copy.IsActive
            && copy.Status == "Available"
            && !copy.HasActiveBorrowing;
        if (!copyIsAvailable)
        {
            messages.Add("The selected physical copy is not currently available.");
        }

        return new IssueConfirmationViewModel
        {
            UserId = user.Id,
            UserName = user.UserName ?? string.Empty,
            Email = user.Email,
            BookCopyId = bookCopyId,
            Title = copy?.Title ?? "Unavailable copy",
            ISBN = copy?.ISBN ?? string.Empty,
            AccessionNumber = copy?.AccessionNumber ?? string.Empty,
            CurrentPrice = copy?.CurrentPrice ?? 0m,
            IsEligible = eligibility.CanBorrow && copyIsAvailable,
            EligibilityMessages = messages
        };
    }

    private async Task<IActionResult> LoadBorrowingsAsync(string? search, bool activeOnly)
    {
        var query = libraryDb.Borrowings.AsNoTracking();
        if (activeOnly)
        {
            query = query.Where(borrowing => borrowing.Status == "Active");
        }

        var term = search?.Trim();
        if (!string.IsNullOrWhiteSpace(term))
        {
            var matchingUserIds = await identityDb.Users.AsNoTracking()
                .Where(user => (user.UserName != null && user.UserName.Contains(term))
                    || (user.Email != null && user.Email.Contains(term)))
                .Select(user => user.Id)
                .ToListAsync();

            query = query.Where(borrowing =>
                borrowing.BookCopy.AccessionNumber.Contains(term)
                || borrowing.BookCopy.Book.Title.Contains(term)
                || borrowing.BookCopy.Book.ISBN.Contains(term)
                || matchingUserIds.Contains(borrowing.BorrowerUserId));
        }

        var rows = await query.OrderByDescending(borrowing => borrowing.IssuedAtUtc)
            .Select(borrowing => new
            {
                borrowing.BorrowingId,
                borrowing.BorrowerUserId,
                borrowing.BookCopy.Book.Title,
                borrowing.BookCopy.Book.ISBN,
                borrowing.BookCopy.AccessionNumber,
                borrowing.Status,
                borrowing.IssuedAtUtc,
                borrowing.DueAtUtc
            })
            .Take(500)
            .ToListAsync();

        var userIds = rows.Select(row => row.BorrowerUserId).Distinct().ToList();
        var names = await identityDb.Users.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .Select(user => new { user.Id, user.UserName })
            .ToDictionaryAsync(user => user.Id, user => user.UserName ?? "(unknown user)");

        var model = new BorrowingSearchViewModel
        {
            Search = search,
            ActiveOnly = activeOnly,
            PakistanTimeZoneName = PakistanTimeZone.Info.DisplayName,
            Borrowings = rows.Select(row => new BorrowingListItemViewModel
            {
                BorrowingId = row.BorrowingId,
                BorrowerName = names.GetValueOrDefault(row.BorrowerUserId, "(unknown user)"),
                Title = row.Title,
                ISBN = row.ISBN,
                AccessionNumber = row.AccessionNumber,
                Status = row.Status,
                IssuedAtPakistan = PakistanTimeZone.ConvertUtc(row.IssuedAtUtc),
                DueAtPakistan = PakistanTimeZone.ConvertUtc(row.DueAtUtc)
            }).ToList()
        };

        return View(activeOnly ? "ActiveBorrowings" : "SearchBorrowings", model);
    }

    private async Task<BorrowingDetailsViewModel?> GetBorrowingDetailsAsync(int id)
    {
        var row = await libraryDb.Borrowings.AsNoTracking()
            .Where(borrowing => borrowing.BorrowingId == id)
            .Select(borrowing => new
            {
                borrowing.BorrowingId,
                borrowing.BorrowerUserId,
                borrowing.IssuedByUserId,
                borrowing.ReceivedByUserId,
                borrowing.BookCopyId,
                borrowing.IssuedAtUtc,
                borrowing.DueAtUtc,
                borrowing.ReturnedAtUtc,
                borrowing.BookPriceSnapshot,
                borrowing.FineRateSnapshot,
                borrowing.Status,
                BookTitle = borrowing.BookCopy.Book.Title,
                borrowing.BookCopy.Book.ISBN,
                borrowing.BookCopy.AccessionNumber,
                CopyStatus = borrowing.BookCopy.Status
            })
            .SingleOrDefaultAsync();
        if (row is null) return null;

        var peopleIds = new[] { row.BorrowerUserId, row.IssuedByUserId, row.ReceivedByUserId }
            .Where(userId => userId is not null).Distinct().ToArray();
        var people = await identityDb.Users.AsNoTracking()
            .Where(user => peopleIds.Contains(user.Id))
            .Select(user => new { user.Id, user.UserName, user.Email })
            .ToDictionaryAsync(user => user.Id);
        var charge = await libraryDb.FineCharges.AsNoTracking()
            .Where(item => item.BorrowingId == id)
            .Select(item => new
            {
                item.CompletedOverdueHours,
                item.ChargeAmount,
                FineStatus = item.Fine.Status,
                FineOutstandingAmount = item.Fine.OutstandingAmount
            })
            .SingleOrDefaultAsync();
        var fine = await libraryDb.Fines.AsNoTracking()
            .Where(item => item.BorrowerUserId == row.BorrowerUserId && item.BookCopyId == row.BookCopyId)
            .Select(item => new { item.Status, item.OutstandingAmount })
            .SingleOrDefaultAsync();

        return new BorrowingDetailsViewModel
        {
            BorrowingId = row.BorrowingId,
            BorrowerName = people.GetValueOrDefault(row.BorrowerUserId)?.UserName ?? "(unknown user)",
            BorrowerEmail = people.GetValueOrDefault(row.BorrowerUserId)?.Email ?? string.Empty,
            IssuedByName = people.GetValueOrDefault(row.IssuedByUserId)?.UserName ?? "(unknown account)",
            ReceivedByName = row.ReceivedByUserId is null ? null : people.GetValueOrDefault(row.ReceivedByUserId)?.UserName,
            BookCopyId = row.BookCopyId,
            BookTitle = row.BookTitle,
            ISBN = row.ISBN,
            AccessionNumber = row.AccessionNumber,
            CopyStatus = row.CopyStatus,
            IssuedAtPakistan = PakistanTimeZone.ConvertUtc(row.IssuedAtUtc),
            DueAtPakistan = PakistanTimeZone.ConvertUtc(row.DueAtUtc),
            ReturnedAtPakistan = row.ReturnedAtUtc.HasValue
                ? PakistanTimeZone.ConvertUtc(row.ReturnedAtUtc.Value)
                : null,
            BookPriceSnapshot = row.BookPriceSnapshot,
            FineRateSnapshot = row.FineRateSnapshot,
            Status = row.Status,
            CompletedOverdueHours = charge?.CompletedOverdueHours,
            ChargeAmount = charge?.ChargeAmount,
            FineStatus = fine?.Status ?? charge?.FineStatus,
            FineOutstandingAmount = fine?.OutstandingAmount ?? charge?.FineOutstandingAmount,
            PakistanTimeZoneName = PakistanTimeZone.Info.DisplayName
        };
    }
}
