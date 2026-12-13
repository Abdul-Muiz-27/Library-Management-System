using System.Data;
using System.Text.Json;
using Library_Management_System.Models;
using Library_Management_System.Models.Identity;
using Library_Management_System.Models.Library;
using Library_Management_System.ViewModels.Librarian;
using Library_Management_System.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Controllers;

[Authorize(Policy = ApplicationPolicies.LibrarianOnly)]
public sealed class LibrarianController(
    LibraryDbContext libraryDb,
    UserManager<ApplicationUser> userManager) : Controller
{
    private const decimal MaximumBookPrice = 99999999999999999999999999.99m;

    [HttpGet]
    public async Task<IActionResult> Index(string? search, bool? isActive)
    {
        var books = libraryDb.Books.AsNoTracking();
        var term = search?.Trim();
        if (!string.IsNullOrWhiteSpace(term))
        {
            books = books.Where(book => book.Title.Contains(term) || book.ISBN.Contains(term));
        }

        if (isActive.HasValue)
        {
            books = books.Where(book => book.IsActive == isActive.Value);
        }

        var items = await books
            .OrderBy(book => book.Title)
            .Select(book => new BookListItemViewModel
            {
                BookId = book.BookId,
                ISBN = book.ISBN,
                Title = book.Title,
                AuthorNames = book.AuthorNames,
                Category = book.Category,
                Publisher = book.Publisher,
                CurrentPrice = book.CurrentPrice,
                IsActive = book.IsActive,
                TotalCopies = book.BookCopies.Count,
                AvailableCopies = book.BookCopies.Count(copy => copy.Status == "Available"),
                BorrowedCopies = book.BookCopies.Count(copy => copy.Status == "Borrowed")
            })
            .ToListAsync();

        return View(new BookListViewModel { Search = search, IsActive = isActive, Books = items });
    }

    [HttpGet]
    public IActionResult CreateBook() => View("BookForm", new BookFormViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateBook(BookFormViewModel model)
    {
        ValidatePrice(model.CurrentPrice);
        if (!ModelState.IsValid)
        {
            return View("BookForm", model);
        }

        var actor = await CurrentActorAsync();
        if (actor is null) return Unauthorized();

        await using var transaction = await libraryDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var book = new Book
        {
            ISBN = model.ISBN.Trim(),
            Title = model.Title.Trim(),
            AuthorNames = CleanOptional(model.AuthorNames),
            Category = CleanOptional(model.Category),
            Publisher = CleanOptional(model.Publisher),
            Subtitle = CleanOptional(model.Subtitle),
            Edition = CleanOptional(model.Edition),
            PublicationYear = model.PublicationYear,
            Description = CleanOptional(model.Description),
            Language = CleanOptional(model.Language),
            CurrentPrice = model.CurrentPrice,
            IsActive = true
        };
        libraryDb.Books.Add(book);
        try
        {
            await libraryDb.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync();
            ModelState.AddModelError(nameof(model.ISBN), "That ISBN is already assigned to another book.");
            return View("BookForm", model);
        }

        AddAudit(actor, "BookCreated", "Book", book.BookId.ToString(), new
        {
            book.ISBN, book.Title, book.AuthorNames, book.Category, book.Publisher, book.CurrentPrice
        });
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["Success"] = "The book title was created.";
        return RedirectToAction(nameof(Details), new { id = book.BookId });
    }

    [HttpGet]
    public async Task<IActionResult> EditBook(int id)
    {
        var book = await libraryDb.Books.AsNoTracking().SingleOrDefaultAsync(book => book.BookId == id);
        if (book is null) return NotFound();
        return View("BookForm", ToForm(book));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditBook(int id, BookFormViewModel model)
    {
        model.BookId = id;
        if (!ModelState.ContainsKey(nameof(model.CurrentPrice)))
            ModelState.AddModelError(nameof(model.CurrentPrice), "Current price must be provided.");
        ValidatePrice(model.CurrentPrice);
        if (!ModelState.IsValid) return View("BookForm", model);

        var actor = await CurrentActorAsync();
        if (actor is null) return Unauthorized();

        await using var transaction = await libraryDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var book = await libraryDb.Books.SingleOrDefaultAsync(book => book.BookId == id);
        if (book is null) return NotFound();

        var previousIsbn = book.ISBN;
        book.ISBN = model.ISBN.Trim();
        book.Title = model.Title.Trim();
        if (ModelState.ContainsKey(nameof(model.AuthorNames))) book.AuthorNames = CleanOptional(model.AuthorNames);
        if (ModelState.ContainsKey(nameof(model.Category))) book.Category = CleanOptional(model.Category);
        if (ModelState.ContainsKey(nameof(model.Publisher))) book.Publisher = CleanOptional(model.Publisher);
        if (ModelState.ContainsKey(nameof(model.Subtitle))) book.Subtitle = CleanOptional(model.Subtitle);
        if (ModelState.ContainsKey(nameof(model.Edition))) book.Edition = CleanOptional(model.Edition);
        if (ModelState.ContainsKey(nameof(model.PublicationYear))) book.PublicationYear = model.PublicationYear;
        if (ModelState.ContainsKey(nameof(model.Description))) book.Description = CleanOptional(model.Description);
        if (ModelState.ContainsKey(nameof(model.Language))) book.Language = CleanOptional(model.Language);
        book.CurrentPrice = model.CurrentPrice;

        try
        {
            await libraryDb.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync();
            ModelState.AddModelError(nameof(model.ISBN), "That ISBN is already assigned to another book.");
            return View("BookForm", model);
        }

        AddAudit(actor, "BookMetadataUpdated", "Book", book.BookId.ToString(), new
        {
            previousIsbn,
            book.ISBN,
            book.Title,
            book.AuthorNames,
            book.Category,
            book.Publisher,
            book.Subtitle,
            book.Edition,
            book.PublicationYear,
            book.Description,
            book.Language,
            book.CurrentPrice
        });
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["Success"] = "Book metadata was updated. Existing borrowing price snapshots were not changed.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var book = await libraryDb.Books.AsNoTracking()
            .Where(book => book.BookId == id)
            .Select(book => new BookDetailsViewModel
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
                IsActive = book.IsActive,
                TotalCopies = book.BookCopies.Count,
                AvailableCopies = book.BookCopies.Count(copy => copy.Status == "Available"),
                BorrowedCopies = book.BookCopies.Count(copy => copy.Status == "Borrowed")
            })
            .SingleOrDefaultAsync();

        return book is null ? NotFound() : View(book);
    }

    [HttpGet]
    public async Task<IActionResult> ChangeBookStatus(int id, bool activate)
    {
        var book = await libraryDb.Books.AsNoTracking().SingleOrDefaultAsync(book => book.BookId == id);
        if (book is null) return NotFound();
        if (book.IsActive == activate) return RedirectToAction(nameof(Details), new { id });

        return View("ConfirmBookStatus", new BookStatusConfirmationViewModel
        {
            BookId = book.BookId,
            Title = book.Title,
            Activate = activate
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeBookStatus(int id, bool activate, bool confirm)
    {
        if (!confirm)
        {
            TempData["Error"] = "Confirm the book status change before continuing.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var actor = await CurrentActorAsync();
        if (actor is null) return Unauthorized();

        await using var transaction = await libraryDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var book = await libraryDb.Books.SingleOrDefaultAsync(book => book.BookId == id);
        if (book is null) return NotFound();
        if (book.IsActive == activate)
        {
            await transaction.CommitAsync();
            return RedirectToAction(nameof(Details), new { id });
        }

        book.IsActive = activate;
        await libraryDb.SaveChangesAsync();
        AddAudit(actor, activate ? "BookReactivated" : "BookDeactivated", "Book", id.ToString(),
            new { book.ISBN, book.Title, isActive = activate });
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["Success"] = activate ? "The book was reactivated." : "The book was deactivated. Its copies and history were preserved.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Copies(int id, string? search)
    {
        var book = await libraryDb.Books.AsNoTracking()
            .Where(book => book.BookId == id)
            .Select(book => new { book.BookId, book.Title, book.IsActive })
            .SingleOrDefaultAsync();
        if (book is null) return NotFound();

        var copies = libraryDb.BookCopies.AsNoTracking().Where(copy => copy.BookId == id);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            copies = copies.Where(copy => copy.AccessionNumber.Contains(term));
        }

        var model = new BookCopiesViewModel
        {
            BookId = book.BookId,
            BookTitle = book.Title,
            BookIsActive = book.IsActive,
            Search = search,
            Copies = await copies.OrderBy(copy => copy.AccessionNumber)
                .Select(copy => new BookCopyListItemViewModel
                {
                    BookCopyId = copy.BookCopyId,
                    AccessionNumber = copy.AccessionNumber,
                    Status = copy.Status,
                    CreatedAtUtc = copy.CreatedAtUtc
                }).ToListAsync()
        };
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> CreateCopy(int bookId)
    {
        var book = await libraryDb.Books.AsNoTracking()
            .Where(book => book.BookId == bookId)
            .Select(book => new { book.BookId, book.Title, book.IsActive })
            .SingleOrDefaultAsync();
        if (book is null) return NotFound();
        if (!book.IsActive)
        {
            TempData["Error"] = "Copies cannot be added to an inactive book. Reactivate it first.";
            return RedirectToAction(nameof(Copies), new { id = bookId });
        }

        return View("CopyForm", new BookCopyFormViewModel { BookId = book.BookId, BookTitle = book.Title });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCopy(int bookId, BookCopyFormViewModel model)
    {
        model.BookId = bookId;
        var book = await libraryDb.Books.AsNoTracking()
            .Where(book => book.BookId == bookId)
            .Select(book => new { book.BookId, book.Title, book.IsActive })
            .SingleOrDefaultAsync();
        if (book is null) return NotFound();
        model.BookTitle = book.Title;

        if (!book.IsActive)
            ModelState.AddModelError(string.Empty, "Copies cannot be added to an inactive book. Reactivate it first.");
        if (!ModelState.IsValid) return View("CopyForm", model);

        var actor = await CurrentActorAsync();
        if (actor is null) return Unauthorized();

        await using var transaction = await libraryDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var currentBook = await libraryDb.Books.SingleOrDefaultAsync(item => item.BookId == bookId);
        if (currentBook is null) return NotFound();
        if (!currentBook.IsActive)
        {
            ModelState.AddModelError(string.Empty, "Copies cannot be added to an inactive book.");
            return View("CopyForm", model);
        }

        var copy = new BookCopy
        {
            BookId = bookId,
            AccessionNumber = model.AccessionNumber.Trim(),
            Status = "Available"
        };
        libraryDb.BookCopies.Add(copy);
        try
        {
            await libraryDb.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync();
            ModelState.AddModelError(nameof(model.AccessionNumber), "That accession number is already assigned to a copy.");
            return View("CopyForm", model);
        }

        AddAudit(actor, "PhysicalCopyCreated", "BookCopy", copy.BookCopyId.ToString(), new
        {
            copy.BookId, copy.AccessionNumber, copy.Status
        });
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["Success"] = "The physical copy was added with Available status.";
        return RedirectToAction(nameof(Copies), new { id = bookId });
    }

    [HttpGet]
    public async Task<IActionResult> EditCopy(int id)
    {
        var copy = await libraryDb.BookCopies.AsNoTracking()
            .Where(copy => copy.BookCopyId == id)
            .Select(copy => new BookCopyFormViewModel
            {
                BookCopyId = copy.BookCopyId,
                BookId = copy.BookId,
                BookTitle = copy.Book.Title,
                AccessionNumber = copy.AccessionNumber,
                CurrentStatus = copy.Status,
                CreatedAtUtc = copy.CreatedAtUtc
            }).SingleOrDefaultAsync();
        return copy is null ? NotFound() : View("CopyForm", copy);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCopy(int id, BookCopyFormViewModel model)
    {
        if (!ModelState.IsValid) return await ReturnCopyFormAsync(id, model);
        var actor = await CurrentActorAsync();
        if (actor is null) return Unauthorized();

        await using var transaction = await libraryDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var copy = await libraryDb.BookCopies.SingleOrDefaultAsync(copy => copy.BookCopyId == id);
        if (copy is null) return NotFound();
        var oldAccession = copy.AccessionNumber;
        copy.AccessionNumber = model.AccessionNumber.Trim();

        try
        {
            await libraryDb.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync();
            ModelState.AddModelError(nameof(model.AccessionNumber), "That accession number is already assigned to a copy.");
            return await ReturnCopyFormAsync(id, model);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync();
            TempData["Error"] = "This copy changed while you were editing it. Review the latest values and try again.";
            return RedirectToAction(nameof(Copies), new { id = copy.BookId });
        }

        AddAudit(actor, "PhysicalCopyUpdated", "BookCopy", id.ToString(), new
        {
            copy.BookId,
            previousAccessionNumber = oldAccession,
            accessionNumber = copy.AccessionNumber,
            copy.Status
        });
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["Success"] = "The physical-copy information was updated.";
        return RedirectToAction(nameof(Copies), new { id = copy.BookId });
    }

    [HttpGet]
    public async Task<IActionResult> DeleteCopy(int id)
    {
        var model = await GetCopyDeletionViewModelAsync(id);
        return model is null ? NotFound() : View("ConfirmDeleteCopy", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCopy(int id, bool confirm)
    {
        var copyInfo = await libraryDb.BookCopies.AsNoTracking()
            .Where(copy => copy.BookCopyId == id)
            .Select(copy => new { copy.BookCopyId, copy.BookId })
            .SingleOrDefaultAsync();
        if (copyInfo is null) return NotFound();
        if (!confirm)
        {
            TempData["Error"] = "Confirm the copy deletion before continuing.";
            return RedirectToAction(nameof(Copies), new { id = copyInfo.BookId });
        }

        var actor = await CurrentActorAsync();
        if (actor is null) return Unauthorized();

        await using var transaction = await libraryDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var copy = await libraryDb.BookCopies.SingleOrDefaultAsync(copy => copy.BookCopyId == id);
        if (copy is null) return NotFound();
        var hasBorrowingHistory = await libraryDb.Borrowings.AnyAsync(borrowing => borrowing.BookCopyId == id);
        var hasFineRecords = await libraryDb.Fines.AnyAsync(fine => fine.BookCopyId == id);
        if (hasBorrowingHistory || hasFineRecords)
        {
            await transaction.CommitAsync();
            TempData["Error"] = "This copy has borrowing or fine history and cannot be permanently deleted. Its history has been preserved.";
            return RedirectToAction(nameof(Copies), new { id = copy.BookId });
        }

        var accessionNumber = copy.AccessionNumber;
        var bookId = copy.BookId;
        libraryDb.BookCopies.Remove(copy);
        try
        {
            await libraryDb.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync();
            TempData["Error"] = "This copy changed while deletion was being confirmed. Review its current history and try again.";
            return RedirectToAction(nameof(Copies), new { id = bookId });
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync();
            TempData["Error"] = "The copy is now referenced by a transaction and was not deleted.";
            return RedirectToAction(nameof(Copies), new { id = bookId });
        }

        AddAudit(actor, "PhysicalCopyDeleted", "BookCopy", id.ToString(), new
        {
            bookId,
            accessionNumber,
            borrowingHistoryChecked = true,
            fineHistoryChecked = true
        });
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["Success"] = "The physical copy was permanently deleted.";
        return RedirectToAction(nameof(Copies), new { id = bookId });
    }

    private async Task<IActionResult> ReturnCopyFormAsync(int id, BookCopyFormViewModel model)
    {
        var values = await libraryDb.BookCopies.AsNoTracking()
            .Where(copy => copy.BookCopyId == id)
            .Select(copy => new { copy.BookId, copy.Book.Title, copy.Status, copy.CreatedAtUtc })
            .SingleOrDefaultAsync();
        if (values is null) return NotFound();
        model.BookCopyId = id;
        model.BookId = values.BookId;
        model.BookTitle = values.Title;
        model.CurrentStatus = values.Status;
        model.CreatedAtUtc = values.CreatedAtUtc;
        return View("CopyForm", model);
    }

    private async Task<BookCopyDeleteViewModel?> GetCopyDeletionViewModelAsync(int id)
    {
        return await libraryDb.BookCopies.AsNoTracking()
            .Where(copy => copy.BookCopyId == id)
            .Select(copy => new BookCopyDeleteViewModel
            {
                BookCopyId = copy.BookCopyId,
                BookId = copy.BookId,
                BookTitle = copy.Book.Title,
                AccessionNumber = copy.AccessionNumber,
                Status = copy.Status,
                HasBorrowingHistory = copy.Borrowings.Any(),
                HasFineRecords = copy.Fines.Any()
            }).SingleOrDefaultAsync();
    }

    private async Task<ApplicationUser?> CurrentActorAsync() => await userManager.GetUserAsync(User);

    private void AddAudit(ApplicationUser actor, string action, string entity, string recordId, object details)
    {
        libraryDb.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actor.Id,
            ActorNameSnapshot = actor.UserName ?? actor.Id,
            ActionType = action,
            EntityName = entity,
            AffectedRecordId = recordId,
            OccurredAtUtc = DateTime.UtcNow,
            DetailsJson = JsonSerializer.Serialize(details)
        });
    }

    private void ValidatePrice(decimal price)
    {
        if (price <= 0)
            ModelState.AddModelError(nameof(BookFormViewModel.CurrentPrice), "Current price must be greater than zero.");
        else if (price > MaximumBookPrice || decimal.Round(price, 2, MidpointRounding.ToZero) != price)
            ModelState.AddModelError(nameof(BookFormViewModel.CurrentPrice), "Enter a price that fits DECIMAL(28,2), with no more than two decimal places.");
    }

    private static string? CleanOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private static BookFormViewModel ToForm(Book book) => new()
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
        CurrentPrice = book.CurrentPrice
    };
}
