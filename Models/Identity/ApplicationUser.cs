using Microsoft.AspNetCore.Identity;

namespace Library_Management_System.Models.Identity;

public sealed class ApplicationUser : IdentityUser
{
    public bool IsActive { get; set; } = true;
}
