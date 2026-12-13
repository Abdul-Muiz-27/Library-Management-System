using Library_Management_System.Models;
using Library_Management_System.Models.Identity;
using Library_Management_System.ViewModels.User;
using Library_Management_System.Security;
using Library_Management_System.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Controllers;

[Authorize(Policy = ApplicationPolicies.UserOnly)]
public sealed class UserController(
    LibraryDbContext libraryDb,
    UserManager<ApplicationUser> userManager) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();

        var nowUtc = DateTime.UtcNow;
        var activeRows = await libraryDb.Borrowings.AsNoTracking()
            .Where(borrowing => borrowing.BorrowerUserId == userId && borrowing.Status == "Active")
            .OrderBy(borrowing => borrowing.DueAtUtc)
            .Select(borrowing => new
            {
                borrowing.BorrowingId,
                borrowing.IssuedAtUtc,
                borrowing.DueAtUtc,
                borrowing.ReturnedAtUtc,
                borrowing.Status,
                borrowing.BookCopy.AccessionNumber,
                borrowing.BookCopy.Book.ISBN,
                borrowing.BookCopy.Book.Title
            })
            .ToListAsync();

        var model = new UserDashboardViewModel
        {
            ActiveBorrowings = activeRows.Select(row => ToBorrowingView(
                row.BorrowingId, row.IssuedAtUtc, row.DueAtUtc, row.ReturnedAtUtc, row.Status,
                row.AccessionNumber, row.ISBN, row.Title, nowUtc)).ToList(),
            ReturnedBorrowingCount = await libraryDb.Borrowings.CountAsync(borrowing =>
                borrowing.BorrowerUserId == userId && borrowing.Status == "Returned"),
            FineAccountCount = await libraryDb.Fines.CountAsync(fine => fine.BorrowerUserId == userId),
            PakistanTimeZoneName = PakistanTimeZone.Info.DisplayName
        };
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Catalog(string? search)
    {
        var books = libraryDb.Books.AsNoTracking().Where(book => book.IsActive);
        var term = search?.Trim();
        if (!string.IsNullOrWhiteSpace(term))
        {
            books = books.Where(book =>
                book.Title.Contains(term)
                || book.ISBN.Contains(term)
                || (book.AuthorNames != null && book.AuthorNames.Contains(term))
                || (book.Category != null && book.Category.Contains(term))
                || (book.Publisher != null && book.Publisher.Contains(term)));
        }

        var items = await books
            .OrderBy(book => book.Title)
            .Select(book => new CatalogBookItemViewModel
            {
                BookId = book.BookId,
                ISBN = book.ISBN,
                Title = book.Title,
                AuthorNames = book.AuthorNames,
                Category = book.Category,
                Publisher = book.Publisher,
                PublicationYear = book.PublicationYear,
                TotalCopies = book.BookCopies.Count,
                AvailableCopies = book.BookCopies.Count(copy => copy.Status == "Available")
            })
            .ToListAsync();

        return View(new BookCatalogViewModel { Search = search, Books = items });
    }

    [HttpGet]
    public async Task<IActionResult> BookDetails(int id)
    {
        var book = await libraryDb.Books.AsNoTracking()
            .Where(book => book.BookId == id && book.IsActive)
            .Select(book => new CatalogBookDetailsViewModel
            {
                BookId = book.BookId,
                ISBN = book.ISBN,
                Title = book.Title,
                AuthorNames = book.AuthorNames,
                Category = book.Category,
                Publisher = book.Publisher,
                Subtitle = book.Subtitle,
                Edition = book.Edition,
                PublicationYear = book.PublicationYear,
                Description = book.Description,
                Language = book.Language,
                CurrentPrice = book.CurrentPrice,
                TotalCopies = book.BookCopies.Count,
                AvailableCopies = book.BookCopies.Count(copy => copy.Status == "Available")
            })
            .SingleOrDefaultAsync();

        return book is null ? NotFound() : View(book);
    }

    [HttpGet]
    public async Task<IActionResult> ActiveBorrowings()
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();

        var nowUtc = DateTime.UtcNow;
        var rows = await libraryDb.Borrowings.AsNoTracking()
            .Where(borrowing => borrowing.BorrowerUserId == userId && borrowing.Status == "Active")
            .OrderBy(borrowing => borrowing.DueAtUtc)
            .Select(borrowing => new
            {
                borrowing.BorrowingId,
                borrowing.IssuedAtUtc,
                borrowing.DueAtUtc,
                borrowing.ReturnedAtUtc,
                borrowing.Status,
                borrowing.BookCopy.AccessionNumber,
                borrowing.BookCopy.Book.ISBN,
                borrowing.BookCopy.Book.Title
            })
            .ToListAsync();

        return View(new UserBorrowingsViewModel
        {
            Borrowings = rows.Select(row => ToBorrowingView(
                row.BorrowingId, row.IssuedAtUtc, row.DueAtUtc, row.ReturnedAtUtc, row.Status,
                row.AccessionNumber, row.ISBN, row.Title, nowUtc)).ToList(),
            PakistanTimeZoneName = PakistanTimeZone.Info.DisplayName
        });
    }

    [HttpGet]
    public async Task<IActionResult> History()
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();

        var rows = await libraryDb.Borrowings.AsNoTracking()
            .Where(borrowing => borrowing.BorrowerUserId == userId)
            .OrderByDescending(borrowing => borrowing.IssuedAtUtc)
            .Select(borrowing => new
            {
                borrowing.BorrowingId,
                borrowing.IssuedAtUtc,
                borrowing.DueAtUtc,
                borrowing.ReturnedAtUtc,
                borrowing.Status,
                borrowing.BookCopy.AccessionNumber,
                borrowing.BookCopy.Book.ISBN,
                borrowing.BookCopy.Book.Title
            })
            .ToListAsync();

        return View(new UserBorrowingsViewModel
        {
            Borrowings = rows.Select(row => ToBorrowingView(
                row.BorrowingId, row.IssuedAtUtc, row.DueAtUtc, row.ReturnedAtUtc, row.Status,
                row.AccessionNumber, row.ISBN, row.Title, null)).ToList(),
            PakistanTimeZoneName = PakistanTimeZone.Info.DisplayName
        });
    }

    [HttpGet]
    public async Task<IActionResult> Fines()
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();

        var rows = await libraryDb.Fines.AsNoTracking()
            .Where(fine => fine.BorrowerUserId == userId)
            .OrderByDescending(fine => fine.CreatedAtUtc)
            .Select(fine => new
            {
                fine.FineId,
                fine.OutstandingAmount,
                fine.Status,
                fine.CreatedAtUtc,
                BookTitle = fine.BookCopy.Book.Title,
                fine.BookCopy.AccessionNumber
            })
            .ToListAsync();

        var chargeRows = await libraryDb.FineCharges.AsNoTracking()
            .Where(charge => libraryDb.Fines.Any(fine =>
                fine.FineId == charge.FineId && fine.BorrowerUserId == userId))
            .OrderBy(charge => charge.CalculatedAtUtc)
            .Select(charge => new
            {
                charge.FineId,
                charge.BookPriceSnapshot,
                charge.FineRateSnapshot,
                charge.CompletedOverdueHours,
                charge.ChargeAmount,
                charge.CalculatedAtUtc
            })
            .ToListAsync();

        var chargesByFineId = chargeRows.GroupBy(charge => charge.FineId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<UserFineChargeViewModel>)group
                .Select(charge => new UserFineChargeViewModel
                {
                    BookPriceSnapshot = charge.BookPriceSnapshot,
                    FineRateSnapshot = charge.FineRateSnapshot,
                    CompletedOverdueHours = charge.CompletedOverdueHours,
                    ChargeAmount = charge.ChargeAmount,
                    CalculatedAtPakistan = PakistanTimeZone.ConvertUtc(charge.CalculatedAtUtc)
                }).ToList());

        var fines = rows.Select(row => new UserFineViewModel
        {
            FineId = row.FineId,
            BookTitle = row.BookTitle,
            AccessionNumber = row.AccessionNumber,
            OutstandingAmount = row.OutstandingAmount,
            Status = row.Status,
            CreatedAtPakistan = PakistanTimeZone.ConvertUtc(row.CreatedAtUtc),
            Charges = chargesByFineId.GetValueOrDefault(row.FineId, [])
        }).ToList();

        return View(new UserFineListViewModel
        {
            Fines = fines,
            PakistanTimeZoneName = PakistanTimeZone.Info.DisplayName
        });
    }

    private string? CurrentUserId() => userManager.GetUserId(User);

    private static UserBorrowingViewModel ToBorrowingView(
        int borrowingId,
        DateTime issuedAtUtc,
        DateTime dueAtUtc,
        DateTime? returnedAtUtc,
        string status,
        string accessionNumber,
        string isbn,
        string title,
        DateTime? nowUtc)
    {
        var view = new UserBorrowingViewModel
        {
            BorrowingId = borrowingId,
            BookTitle = title,
            ISBN = isbn,
            AccessionNumber = accessionNumber,
            IssuedAtPakistan = PakistanTimeZone.ConvertUtc(issuedAtUtc),
            DueAtPakistan = PakistanTimeZone.ConvertUtc(dueAtUtc),
            ReturnedAtPakistan = returnedAtUtc is DateTime returned
                ? PakistanTimeZone.ConvertUtc(returned)
                : null,
            Status = status
        };

        if (nowUtc.HasValue && status == "Active")
        {
            var dueUtc = DateTime.SpecifyKind(dueAtUtc, DateTimeKind.Utc);
            var difference = dueUtc - nowUtc.Value;
            view.IsOverdue = difference <= TimeSpan.Zero;
            view.TimeStatusText = view.IsOverdue
                ? $"Overdue by {FormatDuration(difference.Duration())}"
                : $"Remaining: {FormatDuration(difference)}";
        }

        return view;
    }

    private static string FormatDuration(TimeSpan duration)
    {
        var totalMinutes = (long)Math.Ceiling(duration.TotalMinutes);
        var days = totalMinutes / (24 * 60);
        var hours = totalMinutes % (24 * 60) / 60;
        var minutes = totalMinutes % 60;

        return days > 0
            ? $"{days}d {hours}h {minutes}m"
            : hours > 0 ? $"{hours}h {minutes}m" : $"{minutes}m";
    }
}
