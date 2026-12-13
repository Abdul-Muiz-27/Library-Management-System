using System.Text.Json;
using Library_Management_System.Models;
using Library_Management_System.Models.Identity;
using Library_Management_System.Models.Library;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Security;

public static class InitialAdminProvisioner
{
    public static async Task RunAsync(IServiceProvider services)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            throw new InvalidOperationException(
                "Initial Admin setup requires an interactive terminal so the password can be entered securely.");
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var identityDb = services.GetRequiredService<ApplicationIdentityDbContext>();
        var libraryDb = services.GetRequiredService<LibraryDbContext>();

        await using var transaction = await AccountDataTransaction.BeginAsync(identityDb, libraryDb);

        if ((await userManager.GetUsersInRoleAsync(ApplicationRoles.Admin)).Count > 0)
        {
            Console.WriteLine("An Admin account already exists. No account was created.");
            return;
        }

        Console.Write("Initial Admin username: ");
        var userName = (Console.ReadLine() ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(userName))
        {
            Console.Error.WriteLine("A username is required. No account was created.");
            return;
        }

        Console.Write("Email (optional): ");
        var emailInput = (Console.ReadLine() ?? string.Empty).Trim();
        var email = string.IsNullOrWhiteSpace(emailInput) ? null : emailInput;

        Console.Write("Password: ");
        var password = ReadPassword();
        Console.WriteLine();
        Console.Write("Confirm password: ");
        var confirmation = ReadPassword();
        Console.WriteLine();

        if (password != confirmation)
        {
            Console.Error.WriteLine("Passwords did not match. No account was created.");
            return;
        }

        var user = new ApplicationUser
        {
            UserName = userName,
            Email = email,
            IsActive = true
        };

        var createResult = await userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
        {
            WriteIdentityErrors(createResult);
            return;
        }

        var roleResult = await userManager.AddToRoleAsync(user, ApplicationRoles.Admin);
        if (!roleResult.Succeeded)
        {
            WriteIdentityErrors(roleResult);
            return;
        }

        libraryDb.AuditLogs.Add(new AuditLog
        {
            ActorUserId = null,
            ActorNameSnapshot = "Initial Admin setup",
            ActionType = "InitialAdminProvisioned",
            EntityName = "ApplicationUser",
            AffectedRecordId = user.Id,
            OccurredAtUtc = DateTime.UtcNow,
            DetailsJson = JsonSerializer.Serialize(new
            {
                userName = user.UserName,
                role = ApplicationRoles.Admin
            })
        });

        await libraryDb.SaveChangesAsync();
        await transaction.CommitAsync();
        Console.WriteLine("The initial active Admin account was provisioned.");
    }

    private static string ReadPassword()
    {
        var password = new List<char>();

        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                break;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (password.Count > 0)
                {
                    password.RemoveAt(password.Count - 1);
                }

                continue;
            }

            if (!char.IsControl(key.KeyChar))
            {
                password.Add(key.KeyChar);
            }
        }

        return new string(password.ToArray());
    }

    private static void WriteIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine(error.Code switch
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
            });
        }
    }
}
