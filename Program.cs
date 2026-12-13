using Library_Management_System.Models;
using Library_Management_System.Security;
using Library_Management_System.Services;
using Library_Management_System.Models.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Set a stable application discriminator so protected values can be read across
// releases. Production hosts should set DataProtection:KeysPath to durable,
// access-controlled storage shared by all app instances.
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("LibraryManagementSystem");
var dataProtectionKeysPath = builder.Configuration["DataProtection:KeysPath"];
if (!builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(dataProtectionKeysPath))
{
    throw new InvalidOperationException(
        "The 'DataProtection:KeysPath' setting must point to durable, access-controlled storage outside Development.");
}

if (!string.IsNullOrWhiteSpace(dataProtectionKeysPath))
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));
}

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("The 'DefaultConnection' connection string is not configured.");

builder.Services.AddDbContext<ApplicationIdentityDbContext>(options =>
    options.UseSqlServer(connectionString));
builder.Services.AddDbContext<LibraryDbContext>(options =>
    options.UseSqlServer(connectionString));

builder.Services.AddControllersWithViews();
builder.Services.AddScoped<FineCalculationService>();
builder.Services.AddScoped<BorrowingService>();
builder.Services.AddScoped<FineManagementService>();
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 12;
        options.Password.RequiredUniqueChars = 1;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<ApplicationIdentityDbContext>()
    .AddDefaultTokenProviders();
builder.Services.AddScoped<ActiveUserCookieEvents>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = ".LibraryManagementSystem.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    options.SlidingExpiration = true;
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.EventsType = typeof(ActiveUserCookieEvents);
});
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(ApplicationPolicies.AdminOnly,
        policy => policy.RequireRole(ApplicationRoles.Admin));
    options.AddPolicy(ApplicationPolicies.LibrarianOnly,
        policy => policy.RequireRole(ApplicationRoles.Librarian));
    options.AddPolicy(ApplicationPolicies.UserOnly,
        policy => policy.RequireRole(ApplicationRoles.User));
});

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    await ApplicationRoleSeeder.SeedAsync(scope.ServiceProvider);
}

if (args.Contains("--provision-initial-admin", StringComparer.Ordinal))
{
    await using var setupScope = app.Services.CreateAsyncScope();
    await InitialAdminProvisioner.RunAsync(setupScope.ServiceProvider);
    return;
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program { }
