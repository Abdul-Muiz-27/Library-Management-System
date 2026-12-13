using System.Text.Json;
using Library_Management_System.Models;
using Library_Management_System.ViewModels.Admin;
using Library_Management_System.Models.Identity;
using Library_Management_System.Models.Library;
using Library_Management_System.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Controllers;

[Authorize(Policy = ApplicationPolicies.AdminOnly)]
public sealed class AdminAccountsController(
    UserManager<ApplicationUser> userManager,
    ApplicationIdentityDbContext identityDb,
    LibraryDbContext libraryDb) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, bool? isActive)
    {
        var users = userManager.Users.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            users = users.Where(user =>
                (user.UserName != null && user.UserName.Contains(term))
                || (user.Email != null && user.Email.Contains(term)));
        }

        if (isActive.HasValue)
        {
            users = users.Where(user => user.IsActive == isActive.Value);
        }

        var accounts = await users
            .OrderBy(user => user.UserName)
            .ToListAsync();

        var items = new List<AccountListItemViewModel>(accounts.Count);
        foreach (var account in accounts)
        {
            var roles = await userManager.GetRolesAsync(account);
            items.Add(new AccountListItemViewModel
            {
                Id = account.Id,
                UserName = account.UserName ?? string.Empty,
                Email = account.Email,
                Roles = roles.Count == 0 ? "(none)" : string.Join(", ", roles),
                IsActive = account.IsActive
            });
        }

        return View(new AccountListViewModel
        {
            Search = search,
            IsActive = isActive,
            Accounts = items
        });
    }

    [HttpGet]
    public IActionResult Create() => View(new AccountCreateViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(AccountCreateViewModel model)
    {
        if (!IsManageableRole(model.Role))
        {
            ModelState.AddModelError(nameof(model.Role), "Choose Librarian or User.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        await using var transaction = await AccountDataTransaction.BeginAsync(identityDb, libraryDb);
        var user = new ApplicationUser
        {
            UserName = model.UserName.Trim(),
            Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim(),
            IsActive = true
        };

        var createResult = await userManager.CreateAsync(user, model.Password);
        if (!createResult.Succeeded)
        {
            AddIdentityErrors(createResult);
            return View(model);
        }

        var roleResult = await userManager.AddToRoleAsync(user, model.Role);
        if (!roleResult.Succeeded)
        {
            AddIdentityErrors(roleResult);
            return View(model);
        }

        await AddAuditAsync(
            actionType: "AccountCreated",
            user,
            new { userName = user.UserName, role = model.Role });
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["Success"] = "The account was created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string id)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        var isAdmin = await userManager.IsInRoleAsync(user, ApplicationRoles.Admin);
        var roles = await userManager.GetRolesAsync(user);
        ViewData["IsAdminAccount"] = isAdmin;

        return View(new AccountEditViewModel
        {
            Id = user.Id,
            UserName = user.UserName ?? string.Empty,
            Email = user.Email,
            Role = isAdmin
                ? ApplicationRoles.Admin
                : roles.FirstOrDefault(IsManageableRole) ?? string.Empty
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(AccountEditViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return await ReturnEditViewAsync(model);
        }

        await using var transaction = await AccountDataTransaction.BeginAsync(identityDb, libraryDb);
        var user = await userManager.FindByIdAsync(model.Id);
        if (user is null)
        {
            return NotFound();
        }

        var isAdmin = await userManager.IsInRoleAsync(user, ApplicationRoles.Admin);
        ViewData["IsAdminAccount"] = isAdmin;
        if (!isAdmin && !IsManageableRole(model.Role))
        {
            ModelState.AddModelError(nameof(model.Role), "Choose Librarian or User.");
            return View(model);
        }

        var previousRoles = await userManager.GetRolesAsync(user);
        user.UserName = model.UserName.Trim();
        user.Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim();

        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            AddIdentityErrors(updateResult);
            return View(model);
        }

        string? previousManagedRole = null;
        if (!isAdmin)
        {
            previousManagedRole = previousRoles.FirstOrDefault(IsManageableRole);
            foreach (var oldRole in previousRoles.Where(IsManageableRole))
            {
                if (!string.Equals(oldRole, model.Role, StringComparison.Ordinal))
                {
                    var removeResult = await userManager.RemoveFromRoleAsync(user, oldRole);
                    if (!removeResult.Succeeded)
                    {
                        AddIdentityErrors(removeResult);
                        return View(model);
                    }
                }
            }

            if (!previousRoles.Contains(model.Role, StringComparer.Ordinal))
            {
                var addResult = await userManager.AddToRoleAsync(user, model.Role);
                if (!addResult.Succeeded)
                {
                    AddIdentityErrors(addResult);
                    return View(model);
                }
            }
        }

        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            AddIdentityErrors(stampResult);
            return View(model);
        }

        await AddAuditAsync(
            actionType: "AccountUpdated",
            user,
            new { updatedFields = new[] { "UserName", "Email" } });

        if (!isAdmin && !string.Equals(previousManagedRole, model.Role, StringComparison.Ordinal))
        {
            await AddAuditAsync(
                actionType: "RoleChanged",
                user,
                new { oldRole = previousManagedRole, newRole = model.Role });
        }

        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["Success"] = "The account was updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Deactivate(string id)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        if (!user.IsActive)
        {
            return RedirectToAction(nameof(Index));
        }

        return View("ConfirmDeactivate", ToConfirmation(user));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(string id, bool confirm)
    {
        if (!confirm)
        {
            TempData["Error"] = "Confirm the deactivation before continuing.";
            return RedirectToAction(nameof(Index));
        }

        await using var transaction = await AccountDataTransaction.BeginAsync(identityDb, libraryDb);
        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        if (!user.IsActive)
        {
            return RedirectToAction(nameof(Index));
        }

        if (await IsLastActiveAdminAsync(user))
        {
            TempData["Error"] = "The last active Admin cannot be deactivated.";
            return RedirectToAction(nameof(Index));
        }

        var actor = await CurrentActorAsync();
        if (actor is null)
        {
            return Unauthorized();
        }

        user.IsActive = false;
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            return View("ConfirmDeactivate", ToConfirmation(user));
        }

        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            AddIdentityErrors(stampResult);
            return View("ConfirmDeactivate", ToConfirmation(user));
        }

        await AddAuditAsync("AccountDeactivated", user, new { isActive = false }, actor);
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["Success"] = "The account was deactivated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Reactivate(string id)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        if (user.IsActive)
        {
            return RedirectToAction(nameof(Index));
        }

        return View("ConfirmReactivate", ToConfirmation(user));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reactivate(string id, bool confirm)
    {
        if (!confirm)
        {
            TempData["Error"] = "Confirm the reactivation before continuing.";
            return RedirectToAction(nameof(Index));
        }

        await using var transaction = await AccountDataTransaction.BeginAsync(identityDb, libraryDb);
        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        if (user.IsActive)
        {
            return RedirectToAction(nameof(Index));
        }

        var actor = await CurrentActorAsync();
        if (actor is null)
        {
            return Unauthorized();
        }

        user.IsActive = true;
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            return View("ConfirmReactivate", ToConfirmation(user));
        }

        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            AddIdentityErrors(stampResult);
            return View("ConfirmReactivate", ToConfirmation(user));
        }

        await AddAuditAsync("AccountReactivated", user, new { isActive = true }, actor);
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["Success"] = "The account was reactivated. Its existing role was preserved.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Delete(string id)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        return View("ConfirmDelete", await ToDeleteConfirmationAsync(user));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string id, bool confirm)
    {
        if (!confirm)
        {
            TempData["Error"] = "Confirm the deletion before continuing.";
            return RedirectToAction(nameof(Index));
        }

        await using var transaction = await AccountDataTransaction.BeginAsync(identityDb, libraryDb);
        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        var actor = await CurrentActorAsync();
        if (actor is null)
        {
            return Unauthorized();
        }

        if (string.Equals(actor.Id, user.Id, StringComparison.Ordinal))
        {
            TempData["Error"] = "You cannot permanently delete your own account.";
            return RedirectToAction(nameof(Index));
        }

        if (await IsLastActiveAdminAsync(user))
        {
            TempData["Error"] = "The last active Admin cannot be deleted.";
            return RedirectToAction(nameof(Index));
        }

        if (await HasTransactionHistoryAsync(user.Id))
        {
            TempData["Error"] = "This account has transaction history and cannot be deleted. Deactivate it instead.";
            return RedirectToAction(nameof(Index));
        }

        var userName = user.UserName ?? user.Id;
        var result = await userManager.DeleteAsync(user);
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            return View("ConfirmDelete", await ToDeleteConfirmationAsync(user));
        }

        await AddAuditAsync(
            actionType: "AccountDeleted",
            user,
            new { userName, historyChecked = true },
            actor);
        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["Success"] = "The account was permanently deleted. Related audit history was preserved.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ReturnEditViewAsync(AccountEditViewModel model)
    {
        var user = await userManager.FindByIdAsync(model.Id);
        ViewData["IsAdminAccount"] = user is not null
            && await userManager.IsInRoleAsync(user, ApplicationRoles.Admin);
        return View("Edit", model);
    }

    private async Task AddAuditAsync(
        string actionType,
        ApplicationUser affectedUser,
        object details,
        ApplicationUser? actor = null)
    {
        actor ??= await CurrentActorAsync()
            ?? throw new InvalidOperationException("The acting Admin account could not be resolved.");

        libraryDb.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actor.Id,
            ActorNameSnapshot = actor.UserName ?? actor.Id,
            ActionType = actionType,
            EntityName = "ApplicationUser",
            AffectedRecordId = affectedUser.Id,
            OccurredAtUtc = DateTime.UtcNow,
            DetailsJson = JsonSerializer.Serialize(details)
        });
    }

    private Task<ApplicationUser?> CurrentActorAsync() => userManager.GetUserAsync(User);

    private async Task<bool> IsLastActiveAdminAsync(ApplicationUser user)
    {
        if (!user.IsActive || !await userManager.IsInRoleAsync(user, ApplicationRoles.Admin))
        {
            return false;
        }

        var admins = await userManager.GetUsersInRoleAsync(ApplicationRoles.Admin);
        return admins.Count(admin => admin.IsActive) <= 1;
    }

    private async Task<bool> HasTransactionHistoryAsync(string userId)
    {
        if (await libraryDb.Borrowings.AnyAsync(borrowing =>
                borrowing.BorrowerUserId == userId
                || borrowing.IssuedByUserId == userId
                || borrowing.ReceivedByUserId == userId))
        {
            return true;
        }

        if (await libraryDb.Fines.AnyAsync(fine => fine.BorrowerUserId == userId))
        {
            return true;
        }

        return await libraryDb.FineCharges.AnyAsync(charge =>
            libraryDb.Borrowings.Any(borrowing =>
                borrowing.BorrowingId == charge.BorrowingId
                && (borrowing.BorrowerUserId == userId
                    || borrowing.IssuedByUserId == userId
                    || borrowing.ReceivedByUserId == userId))
            || libraryDb.Fines.Any(fine =>
                fine.FineId == charge.FineId
                && fine.BorrowerUserId == userId));
    }

    private async Task<AccountConfirmationViewModel> ToDeleteConfirmationAsync(ApplicationUser user)
    {
        return new AccountConfirmationViewModel
        {
            Id = user.Id,
            UserName = user.UserName ?? string.Empty,
            IsActive = user.IsActive,
            HasTransactionHistory = await HasTransactionHistoryAsync(user.Id)
        };
    }

    private static AccountConfirmationViewModel ToConfirmation(ApplicationUser user) => new()
    {
        Id = user.Id,
        UserName = user.UserName ?? string.Empty,
        IsActive = user.IsActive
    };

    private static bool IsManageableRole(string? role) =>
        string.Equals(role, ApplicationRoles.Librarian, StringComparison.Ordinal)
        || string.Equals(role, ApplicationRoles.User, StringComparison.Ordinal);

    private void AddIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            var message = error.Code switch
            {
                "DuplicateUserName" => "That username is already in use.",
                "DuplicateEmail" => "That email address is already in use.",
                "InvalidEmail" => "The email address is invalid.",
                "InvalidUserName" => "The username is invalid.",
                "PasswordTooShort" => "The password does not meet the minimum length requirement.",
                "PasswordRequiresNonAlphanumeric" => "The password must include a non-alphanumeric character.",
                "PasswordRequiresDigit" => "The password must include a digit.",
                "PasswordRequiresLower" => "The password must include a lowercase letter.",
                "PasswordRequiresUpper" => "The password must include an uppercase letter.",
                _ => "Identity could not complete the account operation."
            };

            ModelState.AddModelError(string.Empty, message);
        }
    }
}
