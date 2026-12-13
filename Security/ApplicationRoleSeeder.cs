using Microsoft.AspNetCore.Identity;

namespace Library_Management_System.Security;

public static class ApplicationRoleSeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var logger = services.GetRequiredService<ILoggerFactory>()
            .CreateLogger(nameof(ApplicationRoleSeeder));

        foreach (var roleName in ApplicationRoles.All)
        {
            if (await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(new IdentityRole(roleName));
            if (!result.Succeeded && !await roleManager.RoleExistsAsync(roleName))
            {
                var errors = string.Join("; ", result.Errors.Select(error => error.Description));
                logger.LogError("Could not create application role {RoleName}: {Errors}", roleName, errors);
                throw new InvalidOperationException($"Could not create required application role '{roleName}'.");
            }
        }
    }
}
