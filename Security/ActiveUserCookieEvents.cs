using System.Security.Claims;
using Library_Management_System.Models.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Library_Management_System.Security;

public sealed class ActiveUserCookieEvents(
    UserManager<ApplicationUser> userManager,
    IOptions<IdentityOptions> identityOptions) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        await SecurityStampValidator.ValidatePrincipalAsync(context);

        if (context.Principal?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var userId = context.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = userId is null
            ? null
            : await userManager.FindByIdAsync(userId);

        if (user?.IsActive == true)
        {
            var stampClaimType = identityOptions.Value.ClaimsIdentity.SecurityStampClaimType;
            var cookieStamp = context.Principal.FindFirstValue(stampClaimType);

            if (cookieStamp is not null && cookieStamp == user.SecurityStamp)
            {
                return;
            }
        }

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    }
}
