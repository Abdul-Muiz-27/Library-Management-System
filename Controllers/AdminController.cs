using Library_Management_System.Models;
using Library_Management_System.ViewModels.Admin;
using Library_Management_System.Security;
using Library_Management_System.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Controllers;

[Authorize(Policy = ApplicationPolicies.AdminOnly)]
public sealed class AdminController(
    ApplicationIdentityDbContext identityDb,
    LibraryDbContext libraryDb) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var totalAccounts = await identityDb.Users.AsNoTracking().CountAsync();
        var activeAccounts = await identityDb.Users.AsNoTracking()
            .CountAsync(user => user.IsActive);

        var roleCounts = await (
            from userRole in identityDb.UserRoles.AsNoTracking()
            join role in identityDb.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where role.Name != null
            group userRole by role.Name into assignedRoles
            select new { RoleName = assignedRoles.Key!, Count = assignedRoles.Count() })
            .ToDictionaryAsync(item => item.RoleName, item => item.Count);

        var copyCounts = await libraryDb.BookCopies.AsNoTracking()
            .GroupBy(copy => copy.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.Status, item => item.Count);

        var nowUtc = DateTime.UtcNow;
        var activeBorrowings = await libraryDb.Borrowings.AsNoTracking()
            .CountAsync(borrowing => borrowing.Status == "Active");
        var overdueActiveBorrowings = await libraryDb.Borrowings.AsNoTracking()
            .CountAsync(borrowing => borrowing.Status == "Active" && borrowing.DueAtUtc < nowUtc);

        var fineStatistics = await libraryDb.Fines.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Total = group.Count(),
                Paid = group.Count(fine => fine.Status == "Paid"),
                Unpaid = group.Count(fine => fine.Status == "Unpaid"),
                UnpaidBalance = group.Where(fine => fine.Status == "Unpaid")
                    .Sum(fine => (decimal?)fine.OutstandingAmount) ?? 0m
            })
            .SingleOrDefaultAsync();

        var auditRows = await libraryDb.AuditLogs.AsNoTracking()
            .OrderByDescending(audit => audit.OccurredAtUtc)
            .ThenByDescending(audit => audit.AuditLogId)
            .Take(10)
            .Select(audit => new
            {
                audit.ActorNameSnapshot,
                audit.ActionType,
                audit.EntityName,
                audit.AffectedRecordId,
                audit.OccurredAtUtc
            })
            .ToListAsync();

        var model = new AdminDashboardViewModel
        {
            TotalAccounts = totalAccounts,
            ActiveAccounts = activeAccounts,
            DeactivatedAccounts = totalAccounts - activeAccounts,
            AdminAccounts = roleCounts.GetValueOrDefault(ApplicationRoles.Admin),
            LibrarianAccounts = roleCounts.GetValueOrDefault(ApplicationRoles.Librarian),
            UserAccounts = roleCounts.GetValueOrDefault(ApplicationRoles.User),
            ActiveBookTitles = await libraryDb.Books.AsNoTracking()
                .CountAsync(book => book.IsActive),
            TotalPhysicalCopies = copyCounts.Values.Sum(),
            AvailableCopies = copyCounts.GetValueOrDefault("Available"),
            BorrowedCopies = copyCounts.GetValueOrDefault("Borrowed"),
            ActiveBorrowings = activeBorrowings,
            OverdueActiveBorrowings = overdueActiveBorrowings,
            TotalFineAccounts = fineStatistics?.Total ?? 0,
            PaidFineAccounts = fineStatistics?.Paid ?? 0,
            UnpaidFineAccounts = fineStatistics?.Unpaid ?? 0,
            UnpaidFineBalance = fineStatistics?.UnpaidBalance ?? 0m,
            PakistanTimeZoneName = PakistanTimeZone.Info.DisplayName,
            RecentAuditActivity = auditRows.Select(audit => new AdminRecentAuditViewModel
            {
                ActorName = audit.ActorNameSnapshot,
                Action = audit.ActionType,
                EntityType = audit.EntityName,
                RecordIdentifier = audit.AffectedRecordId,
                OccurredAtPakistan = PakistanTimeZone.ConvertUtc(audit.OccurredAtUtc)
            }).ToList()
        };

        return View(model);
    }
}
