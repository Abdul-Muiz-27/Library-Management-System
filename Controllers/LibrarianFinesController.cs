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
public sealed class LibrarianFinesController(
    LibraryDbContext libraryDb,
    ApplicationIdentityDbContext identityDb,
    UserManager<ApplicationUser> userManager,
    FineManagementService fineManagementService) : Controller
{
    private const int PageSize = 25;

    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? status, int page = 1)
    {
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        status = status is "Paid" or "Unpaid" ? status : null;
        page = Math.Max(page, 1);

        var query = libraryDb.Fines.FromSqlInterpolated($"""
            SELECT f.*
            FROM dbo.Fine AS f
            INNER JOIN dbo.AspNetUsers AS u ON u.Id = f.BorrowerUserId
            INNER JOIN dbo.BookCopy AS c ON c.BookCopyId = f.BookCopyId
            INNER JOIN dbo.Book AS b ON b.BookId = c.BookId
            WHERE ({status} IS NULL OR f.Status = {status})
              AND ({search} IS NULL
                   OR CHARINDEX({search}, u.UserName) > 0
                   OR CHARINDEX({search}, u.Email) > 0
                   OR CHARINDEX({search}, b.Title) > 0
                   OR CHARINDEX({search}, b.ISBN) > 0
                   OR CHARINDEX({search}, c.AccessionNumber) > 0)
            """).AsNoTracking();

        var totalCount = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalCount / (double)PageSize);
        if (totalPages > 0) page = Math.Min(page, totalPages);

        var accounts = await query
            .OrderByDescending(fine => fine.UpdatedAtUtc)
            .ThenBy(fine => fine.FineId)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .Select(fine => new FineAccountListItemViewModel
            {
                FineId = fine.FineId,
                BorrowerUserName = string.Empty,
                BookTitle = fine.BookCopy.Book.Title,
                ISBN = fine.BookCopy.Book.ISBN,
                AccessionNumber = fine.BookCopy.AccessionNumber,
                OutstandingAmount = fine.OutstandingAmount,
                Status = fine.Status,
                CreatedAtUtc = fine.CreatedAtUtc,
                UpdatedAtUtc = fine.UpdatedAtUtc
            })
            .ToListAsync();

        var accountIds = accounts.Select(account => account.FineId).ToArray();
        if (accountIds.Length > 0)
        {
            var borrowerIdsByFine = await libraryDb.Fines.AsNoTracking()
                .Where(fine => accountIds.Contains(fine.FineId))
                .Select(fine => new { fine.FineId, fine.BorrowerUserId })
                .ToDictionaryAsync(row => row.FineId, row => row.BorrowerUserId);
            var borrowerIds = borrowerIdsByFine.Values.Distinct().ToArray();
            var borrowers = await identityDb.Users.AsNoTracking()
                .Where(user => borrowerIds.Contains(user.Id))
                .Select(user => new { user.Id, user.UserName, user.Email })
                .ToDictionaryAsync(user => user.Id);
            foreach (var account in accounts)
            {
                if (borrowerIdsByFine.TryGetValue(account.FineId, out var borrowerId)
                    && borrowers.TryGetValue(borrowerId, out var borrower))
                {
                    account.BorrowerUserName = borrower.UserName ?? string.Empty;
                    account.BorrowerEmail = borrower.Email;
                }
            }
        }

        return View(new FineAccountListViewModel
        {
            Search = search,
            Status = status,
            Page = page,
            PageSize = PageSize,
            TotalPages = totalPages,
            TotalCount = totalCount,
            Accounts = accounts
        });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var model = await BuildDetailsAsync(id);
        return model is null ? NotFound() : View(model);
    }

    [HttpGet]
    public async Task<IActionResult> ConfirmMarkPaid(int id, string? message = null)
    {
        var details = await BuildDetailsAsync(id);
        if (details is null) return NotFound();
        if (details.Status != "Unpaid" || details.OutstandingAmount <= 0m)
        {
            return RedirectToAction(nameof(Details), new { id });
        }

        var model = BuildMarkPaidModel(details, message);
        return View("ConfirmMarkPaid", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkPaid(MarkFinePaidViewModel model)
    {
        if (!model.ConfirmCashReceived)
        {
            return await ShowConfirmationErrorAsync(model.FineId,
                "Confirm that the full outstanding amount has already been received in cash.");
        }

        var librarian = await userManager.GetUserAsync(User);
        if (librarian is null) return Challenge();

        var result = await fineManagementService.MarkPaidAsync(
            model.FineId,
            model.ConfirmationToken,
            librarian.Id,
            librarian.UserName ?? librarian.Email ?? "Librarian",
            HttpContext.RequestAborted);

        if (result.Succeeded)
        {
            TempData["FineMessage"] = "The fine account was marked Paid. No cash transaction was recorded in the application.";
            return RedirectToAction(nameof(Details), new { id = model.FineId });
        }

        if (result.BalanceChanged)
        {
            var details = await BuildDetailsAsync(model.FineId);
            if (details is null) return NotFound();
            var refreshed = BuildMarkPaidModel(details, result.ErrorMessage);
            return View("ConfirmMarkPaid", refreshed);
        }

        return await ShowConfirmationErrorAsync(model.FineId,
            result.ErrorMessage ?? "The fine could not be marked Paid.");
    }

    private async Task<IActionResult> ShowConfirmationErrorAsync(int fineId, string message)
    {
        var details = await BuildDetailsAsync(fineId);
        if (details is null) return NotFound();
        if (details.Status != "Unpaid" || details.OutstandingAmount <= 0m)
        {
            TempData["FineMessage"] = message;
            return RedirectToAction(nameof(Details), new { id = fineId });
        }

        return View("ConfirmMarkPaid", BuildMarkPaidModel(details, message));
    }

    private async Task<FineAccountDetailsViewModel?> BuildDetailsAsync(int fineId)
    {
        var fine = await libraryDb.Fines.AsNoTracking()
            .Where(item => item.FineId == fineId)
            .Select(item => new
            {
                item.FineId,
                item.BorrowerUserId,
                item.BookCopyId,
                item.OutstandingAmount,
                item.Status,
                item.CreatedAtUtc,
                item.UpdatedAtUtc,
                item.BookCopy.AccessionNumber,
                item.BookCopy.Book.Title,
                item.BookCopy.Book.ISBN
            })
            .SingleOrDefaultAsync();
        if (fine is null) return null;

        var borrower = await identityDb.Users.AsNoTracking()
            .Where(user => user.Id == fine.BorrowerUserId)
            .Select(user => new { user.UserName, user.Email })
            .SingleOrDefaultAsync();

        var charges = await libraryDb.FineCharges.AsNoTracking()
            .Where(charge => charge.FineId == fineId)
            .OrderBy(charge => charge.CalculatedAtUtc)
            .ThenBy(charge => charge.FineChargeId)
            .Select(charge => new FineChargeHistoryItemViewModel
            {
                FineChargeId = charge.FineChargeId,
                BorrowingId = charge.BorrowingId,
                IssuedAtUtc = charge.Borrowing.IssuedAtUtc,
                DueAtUtc = charge.Borrowing.DueAtUtc,
                ReturnedAtUtc = charge.Borrowing.ReturnedAtUtc!.Value,
                CompletedOverdueHours = charge.CompletedOverdueHours,
                BookPriceSnapshot = charge.BookPriceSnapshot,
                FineRateSnapshot = charge.FineRateSnapshot,
                ChargeAmount = charge.ChargeAmount,
                CalculatedAtUtc = charge.CalculatedAtUtc
            })
            .ToListAsync();

        return new FineAccountDetailsViewModel
        {
            FineId = fine.FineId,
            BorrowerUserName = borrower?.UserName ?? "(account unavailable)",
            BorrowerEmail = borrower?.Email,
            BookTitle = fine.Title,
            ISBN = fine.ISBN,
            BookCopyId = fine.BookCopyId,
            AccessionNumber = fine.AccessionNumber,
            OutstandingAmount = fine.OutstandingAmount,
            Status = fine.Status,
            CreatedAtUtc = fine.CreatedAtUtc,
            UpdatedAtUtc = fine.UpdatedAtUtc,
            Charges = charges
        };
    }

    private MarkFinePaidViewModel BuildMarkPaidModel(FineAccountDetailsViewModel details, string? message)
    {
        var latestChargeId = details.Charges.Count == 0
            ? (int?)null
            : details.Charges.Max(charge => charge.FineChargeId);

        // UpdatedAtUtc and latest charge ID are included in the protected token so a paid,
        // reopened, same-valued account cannot pass as the original confirmation.
        var token = fineManagementService.CreateConfirmationToken(
            details.FineId, details.OutstandingAmount, details.UpdatedAtUtc, latestChargeId);

        return new MarkFinePaidViewModel
        {
            FineId = details.FineId,
            BorrowerUserName = details.BorrowerUserName,
            BookTitle = details.BookTitle,
            AccessionNumber = details.AccessionNumber,
            OutstandingAmount = details.OutstandingAmount,
            ConfirmationToken = token,
            Message = message
        };
    }
}
