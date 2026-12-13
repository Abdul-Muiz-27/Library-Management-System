using System.Net;
using System.Text.RegularExpressions;
using Library_Management_System.Models.Identity;
using Library_Management_System.Security;
using Library_Management_System.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Library_Management_System.Tests.Integration;

public sealed class AuthorizationHttpIntegrationTests
{
    [SqlServerFact]
    public async Task ProtectedRoutes_EnforceIndependentRolesAndRejectAnonymousRequests()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        using var factory = new TestApplicationFactory(scope.ConnectionString);
        using var anonymous = factory.CreateClient(ClientOptions());
        AssertFactoryUsesTestDatabase(factory);

        foreach (var path in new[] { "/Admin", "/Librarian", "/LibrarianFines", "/User" })
        {
            var response = await anonymous.GetAsync(path);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/Account/Login", GetLocationPath(response));
        }

        var admin = await scope.CreateUserAsync(ApplicationRoles.Admin);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var user = await scope.CreateUserAsync(ApplicationRoles.User);
        using var adminClient = factory.CreateClient(ClientOptions());
        using var librarianClient = factory.CreateClient(ClientOptions());
        using var userClient = factory.CreateClient(ClientOptions());
        await LoginAsync(adminClient, admin);
        await LoginAsync(librarianClient, librarian);
        await LoginAsync(userClient, user);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/Admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await librarianClient.GetAsync("/Librarian")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await librarianClient.GetAsync("/LibrarianFines")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await userClient.GetAsync("/User")).StatusCode);
        await AssertDeniedAsync(adminClient, "/Librarian");
        await AssertDeniedAsync(librarianClient, "/Admin");
        await AssertDeniedAsync(userClient, "/Admin");
        await AssertDeniedAsync(userClient, "/Librarian");
        await AssertDeniedAsync(adminClient, "/LibrarianFines");
        await AssertDeniedAsync(userClient, "/LibrarianFines");
    }

    [SqlServerFact]
    public async Task DeactivationAndLogoutInvalidateAuthenticatedAccess_AndReactivationRequiresLogin()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        using var factory = new TestApplicationFactory(scope.ConnectionString);
        var user = await scope.CreateUserAsync(ApplicationRoles.User);
        using var client = factory.CreateClient(ClientOptions());
        AssertFactoryUsesTestDatabase(factory);
        Assert.True(await scope.UserManager.CheckPasswordAsync(user, "Stage13!TestPassword9"));
        await LoginAsync(client, user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/User")).StatusCode);

        user.IsActive = false;
        Assert.True((await scope.UserManager.UpdateAsync(user)).Succeeded);
        Assert.True((await scope.UserManager.UpdateSecurityStampAsync(user)).Succeeded);
        var deactivatedResponse = await client.GetAsync("/User");
        Assert.Equal(HttpStatusCode.Redirect, deactivatedResponse.StatusCode);
        Assert.Equal("/Account/Login", GetLocationPath(deactivatedResponse));

        user.IsActive = true;
        Assert.True((await scope.UserManager.UpdateAsync(user)).Succeeded);
        Assert.True((await scope.UserManager.UpdateSecurityStampAsync(user)).Succeeded);
        var reactivatedResponse = await client.GetAsync("/User");
        Assert.Equal(HttpStatusCode.Redirect, reactivatedResponse.StatusCode);
        Assert.Equal("/Account/Login", GetLocationPath(reactivatedResponse));

        await LoginAsync(client, user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/User")).StatusCode);

        var token = await GetAntiForgeryTokenAsync(client, "/User");
        var logout = await client.PostAsync("/Account/Logout", Form(token));
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal("/Account/Login", GetLocationPath(logout));
        var afterLogout = await client.GetAsync("/User");
        Assert.Equal(HttpStatusCode.Redirect, afterLogout.StatusCode);
        Assert.Equal("/Account/Login", GetLocationPath(afterLogout));
    }

    [SqlServerFact]
    public async Task AdminAccountWorkflow_CreatesEditsDeactivatesReactivatesAndDeletesWithoutHistory()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        using var factory = new TestApplicationFactory(scope.ConnectionString);
        var admin = await scope.CreateUserAsync(ApplicationRoles.Admin);
        using var client = factory.CreateClient(ClientOptions());
        AssertFactoryUsesTestDatabase(factory);
        await LoginAsync(client, admin);

        var createToken = await GetAntiForgeryTokenAsync(client, "/AdminAccounts/Create");
        var createdName = "created-user-" + Guid.NewGuid().ToString("N");
        var create = await client.PostAsync("/AdminAccounts/Create", Form(createToken,
            ("UserName", createdName),
            ("Email", string.Empty),
            ("Password", "Stage13!TestPassword9"),
            ("ConfirmPassword", "Stage13!TestPassword9"),
            ("Role", "User")));
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var createdUser = await scope.UserManager.FindByNameAsync(createdName);
        Assert.NotNull(createdUser);
        scope.TrackUser(createdUser.Id);
        Assert.Contains(ApplicationRoles.User, await scope.UserManager.GetRolesAsync(createdUser));

        var editToken = await GetAntiForgeryTokenAsync(client, $"/AdminAccounts/Edit/{createdUser.Id}");
        var unauthorizedRole = await client.PostAsync("/AdminAccounts/Edit", Form(editToken,
            ("Id", createdUser.Id),
            ("UserName", createdUser.UserName!),
            ("Email", string.Empty),
            ("Role", ApplicationRoles.Admin)));
        Assert.Equal(HttpStatusCode.OK, unauthorizedRole.StatusCode);
        Assert.DoesNotContain(ApplicationRoles.Admin, await scope.UserManager.GetRolesAsync(createdUser));

        editToken = await GetAntiForgeryTokenAsync(client, $"/AdminAccounts/Edit/{createdUser.Id}");
        var roleChange = await client.PostAsync("/AdminAccounts/Edit", Form(editToken,
            ("Id", createdUser.Id),
            ("UserName", "updated-" + createdUser.UserName),
            ("Email", string.Empty),
            ("Role", ApplicationRoles.Librarian)));
        Assert.Equal(HttpStatusCode.Redirect, roleChange.StatusCode);
        Assert.Contains(ApplicationRoles.Librarian, await scope.UserManager.GetRolesAsync(createdUser));

        var deactivateToken = await GetAntiForgeryTokenAsync(client, $"/AdminAccounts/Deactivate/{createdUser.Id}");
        var deactivate = await client.PostAsync($"/AdminAccounts/Deactivate/{createdUser.Id}",
            Form(deactivateToken, ("confirm", "true")));
        Assert.Equal(HttpStatusCode.Redirect, deactivate.StatusCode);
        Assert.False(await scope.IdentityDb.Users.AsNoTracking()
            .Where(account => account.Id == createdUser.Id).Select(account => account.IsActive).SingleAsync());

        var reactivateToken = await GetAntiForgeryTokenAsync(client, $"/AdminAccounts/Reactivate/{createdUser.Id}");
        var reactivate = await client.PostAsync($"/AdminAccounts/Reactivate/{createdUser.Id}",
            Form(reactivateToken, ("confirm", "true")));
        Assert.Equal(HttpStatusCode.Redirect, reactivate.StatusCode);
        Assert.True(await scope.IdentityDb.Users.AsNoTracking()
            .Where(account => account.Id == createdUser.Id).Select(account => account.IsActive).SingleAsync());

        var deleteToken = await GetAntiForgeryTokenAsync(client, $"/AdminAccounts/Delete/{createdUser.Id}");
        var delete = await client.PostAsync($"/AdminAccounts/Delete/{createdUser.Id}",
            Form(deleteToken, ("confirm", "true")));
        Assert.Equal(HttpStatusCode.Redirect, delete.StatusCode);
        Assert.False(await scope.IdentityDb.Users.AsNoTracking().AnyAsync(account => account.Id == createdUser.Id));

        await using var libraryDb = scope.CreateLibraryContext();
        var accountActions = await libraryDb.AuditLogs.AsNoTracking()
            .Where(audit => audit.ActorUserId == admin.Id && audit.AffectedRecordId == createdUser.Id)
            .Select(audit => audit.ActionType).ToListAsync();
        Assert.Contains("AccountCreated", accountActions);
        Assert.Contains("AccountUpdated", accountActions);
        Assert.Contains("RoleChanged", accountActions);
        Assert.Contains("AccountDeactivated", accountActions);
        Assert.Contains("AccountReactivated", accountActions);
        Assert.Contains("AccountDeleted", accountActions);
    }

    [SqlServerFact]
    public async Task AdminAccountSafeguards_BlockDeletionWithHistorySelfDeletionAndLastAdminDeactivation()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var admin = await scope.CreateUserAsync(ApplicationRoles.Admin);
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        var copy = await scope.CreateCopyAsync();
        await scope.CreateActiveBorrowingAsync(borrower, librarian, copy, DateTime.UtcNow.AddDays(1));
        using var factory = new TestApplicationFactory(scope.ConnectionString);
        using var client = factory.CreateClient(ClientOptions());
        AssertFactoryUsesTestDatabase(factory);
        await LoginAsync(client, admin);

        var deleteToken = await GetAntiForgeryTokenAsync(client, $"/AdminAccounts/Delete/{borrower.Id}");
        var blockedDelete = await client.PostAsync($"/AdminAccounts/Delete/{borrower.Id}",
            Form(deleteToken, ("confirm", "true")));
        Assert.Equal(HttpStatusCode.Redirect, blockedDelete.StatusCode);
        Assert.True(await scope.IdentityDb.Users.AsNoTracking().AnyAsync(user => user.Id == borrower.Id));
        Assert.True(await scope.LibraryDb.Borrowings.AsNoTracking().AnyAsync(item => item.BorrowerUserId == borrower.Id));

        deleteToken = await GetAntiForgeryTokenAsync(client, $"/AdminAccounts/Delete/{admin.Id}");
        var selfDelete = await client.PostAsync($"/AdminAccounts/Delete/{admin.Id}",
            Form(deleteToken, ("confirm", "true")));
        Assert.Equal(HttpStatusCode.Redirect, selfDelete.StatusCode);
        Assert.True(await scope.IdentityDb.Users.AsNoTracking().AnyAsync(user => user.Id == admin.Id));

        var deactivateToken = await GetAntiForgeryTokenAsync(client, $"/AdminAccounts/Deactivate/{admin.Id}");
        var lastAdminDeactivate = await client.PostAsync($"/AdminAccounts/Deactivate/{admin.Id}",
            Form(deactivateToken, ("confirm", "true")));
        Assert.Equal(HttpStatusCode.Redirect, lastAdminDeactivate.StatusCode);
        Assert.True(await scope.IdentityDb.Users.AsNoTracking()
            .Where(user => user.Id == admin.Id).Select(user => user.IsActive).SingleAsync());
    }

    private static WebApplicationFactoryClientOptions ClientOptions() => new()
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true
    };

    private static async Task LoginAsync(HttpClient client, ApplicationUser user)
    {
        var token = await GetAntiForgeryTokenAsync(client, "/Account/Login");
        var response = await client.PostAsync("/Account/Login", Form(token,
            ("UserName", user.UserName!),
            ("Password", "Stage13!TestPassword9"),
            ("RememberMe", "false"),
            ("ReturnUrl", string.Empty)));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Redirect,
            $"Login did not redirect. Status {(int)response.StatusCode}; response: {body}");
    }

    private static async Task<string> GetAntiForgeryTokenAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Could not open {path}: {(int)response.StatusCode}");
        var match = Regex.Match(html,
            "<input[^>]*name=\\\"__RequestVerificationToken\\\"[^>]*value=\\\"([^\\\"]+)\\\"",
            RegexOptions.IgnoreCase);
        Assert.True(match.Success, $"No antiforgery token was rendered by {path}.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static FormUrlEncodedContent Form(string token, params (string Name, string Value)[] values)
    {
        var form = values.Select(value => new KeyValuePair<string, string>(value.Name, value.Value)).ToList();
        form.Add(new KeyValuePair<string, string>("__RequestVerificationToken", token));
        return new FormUrlEncodedContent(form);
    }

    private static async Task AssertDeniedAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Account/AccessDenied", GetLocationPath(response));
    }

    private static string GetLocationPath(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString.Split('?')[0];
    }

    private static void AssertFactoryUsesTestDatabase(TestApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var identityDb = scope.ServiceProvider.GetRequiredService<ApplicationIdentityDbContext>();
        Assert.Equal("LibraryManagementSystem_Test", identityDb.Database.GetDbConnection().Database);
    }

    private sealed class TestApplicationFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString
                }));
        }
    }
}
