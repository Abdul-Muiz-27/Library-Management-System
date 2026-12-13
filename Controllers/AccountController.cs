using Library_Management_System.ViewModels.Account;
using Library_Management_System.Models.Identity;
using Library_Management_System.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Library_Management_System.Controllers;

public sealed class AccountController(
    SignInManager<ApplicationUser> signInManager,
    UserManager<ApplicationUser> userManager) : Controller
{
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            var currentUser = await userManager.GetUserAsync(User);
            return currentUser is null
                ? RedirectToAction(nameof(AccessDenied))
                : await RedirectByRoleAsync(currentUser);
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await userManager.FindByNameAsync(model.UserName);
        if (user is null || !user.IsActive)
        {
            ModelState.AddModelError(string.Empty, "Invalid username or password.");
            return View(model);
        }

        var result = await signInManager.PasswordSignInAsync(
            user,
            model.Password,
            model.RememberMe,
            lockoutOnFailure: true);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, "Invalid username or password.");
            return View(model);
        }

        if (!string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
        {
            return LocalRedirect(model.ReturnUrl);
        }

        return await RedirectByRoleAsync(user);
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        ViewData["Message"] = User.Identity?.IsAuthenticated != true
            ? "Please sign in to access that page."
            : !User.IsInRole(ApplicationRoles.Admin)
                && !User.IsInRole(ApplicationRoles.Librarian)
                && !User.IsInRole(ApplicationRoles.User)
                    ? "Your account has no recognized application role. Contact an administrator."
                    : "You are not authorized to access that page.";

        return View();
    }

    private async Task<IActionResult> RedirectByRoleAsync(ApplicationUser user)
    {
        if (await userManager.IsInRoleAsync(user, ApplicationRoles.Admin))
        {
            return RedirectToAction("Index", "Admin");
        }

        if (await userManager.IsInRoleAsync(user, ApplicationRoles.Librarian))
        {
            return RedirectToAction("Index", "Librarian");
        }

        if (await userManager.IsInRoleAsync(user, ApplicationRoles.User))
        {
            return RedirectToAction("Index", "User");
        }

        return RedirectToAction(nameof(AccessDenied));
    }
}
