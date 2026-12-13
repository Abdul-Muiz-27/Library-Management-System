using System.Net;
using System.Text.RegularExpressions;
using Library_Management_System.Models;
using Library_Management_System.Models.Identity;
using Library_Management_System.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Library_Management_System.Tests.Integration;

public sealed class BookManagementHttpIntegrationTests
{
    [SqlServerFact]
    public async Task LibrarianBookAndCopyWorkflow_EnforcesConstraintsAndPreservesHistory()
    {
        await using var scope = await SqlServerTestScope.CreateAsync();
        var librarian = await scope.CreateUserAsync(ApplicationRoles.Librarian);
        var borrower = await scope.CreateUserAsync(ApplicationRoles.User);
        using var factory = new TestApplicationFactory(scope.ConnectionString);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        await LoginAsync(client, librarian);

        var isbn = "T" + Guid.NewGuid().ToString("N")[..19];
        var title = "Maximum-price integration title " + Guid.NewGuid().ToString("N")[..8];
        var createToken = await GetTokenAsync(client, "/Librarian/CreateBook");
        var createBook = await client.PostAsync("/Librarian/CreateBook", Form(createToken,
            ("ISBN", isbn), ("Title", title), ("AuthorNames", "A. Author"),
            ("Category", "Testing"), ("Publisher", "Test Press"),
            ("CurrentPrice", "99999999999999999999999999.99")));
        Assert.Equal(HttpStatusCode.Redirect, createBook.StatusCode);
        var bookId = LastRouteInteger(createBook);
        scope.TrackBook(bookId);

        await using var libraryDb = scope.CreateLibraryContext();
        var savedBook = await libraryDb.Books.AsNoTracking().SingleAsync(book => book.BookId == bookId);
        Assert.Equal(99999999999999999999999999.99m, savedBook.CurrentPrice);

        createToken = await GetTokenAsync(client, "/Librarian/CreateBook");
        var duplicateIsbn = await client.PostAsync("/Librarian/CreateBook", Form(createToken,
            ("ISBN", isbn), ("Title", "Duplicate ISBN"), ("CurrentPrice", "5.00")));
        Assert.Equal(HttpStatusCode.OK, duplicateIsbn.StatusCode);
        Assert.Contains("already assigned", await duplicateIsbn.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        createToken = await GetTokenAsync(client, "/Librarian/CreateBook");
        var zeroPrice = await client.PostAsync("/Librarian/CreateBook", Form(createToken,
            ("ISBN", "Z" + Guid.NewGuid().ToString("N")[..19]),
            ("Title", "Zero price"), ("CurrentPrice", "0")));
        Assert.Equal(HttpStatusCode.OK, zeroPrice.StatusCode);

        var accession = "ACC-" + Guid.NewGuid().ToString("N");
        var copyPath = $"/Librarian/CreateCopy?bookId={bookId}";
        var copyToken = await GetTokenAsync(client, copyPath);
        var addCopy = await client.PostAsync(copyPath, Form(copyToken, ("AccessionNumber", accession)));
        Assert.Equal(HttpStatusCode.Redirect, addCopy.StatusCode);
        var copyId = await libraryDb.BookCopies.AsNoTracking()
            .Where(copy => copy.AccessionNumber == accession).Select(copy => copy.BookCopyId).SingleAsync();
        scope.TrackCopy(copyId);
        Assert.Equal("Available", await libraryDb.BookCopies.AsNoTracking()
            .Where(copy => copy.BookCopyId == copyId).Select(copy => copy.Status).SingleAsync());

        copyToken = await GetTokenAsync(client, copyPath);
        var duplicateAccession = await client.PostAsync(copyPath, Form(copyToken, ("AccessionNumber", accession)));
        Assert.Equal(HttpStatusCode.OK, duplicateAccession.StatusCode);
        Assert.Contains("already assigned", await duplicateAccession.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var statusPath = $"/Librarian/ChangeBookStatus/{bookId}?activate=false";
        var statusToken = await GetTokenAsync(client, statusPath);
        var deactivate = await client.PostAsync($"/Librarian/ChangeBookStatus/{bookId}", Form(statusToken,
            ("activate", "false"), ("confirm", "true")));
        Assert.Equal(HttpStatusCode.Redirect, deactivate.StatusCode);
        Assert.False(await libraryDb.Books.AsNoTracking().Where(book => book.BookId == bookId)
            .Select(book => book.IsActive).SingleAsync());

        statusPath = $"/Librarian/ChangeBookStatus/{bookId}?activate=true";
        statusToken = await GetTokenAsync(client, statusPath);
        var reactivate = await client.PostAsync($"/Librarian/ChangeBookStatus/{bookId}", Form(statusToken,
            ("activate", "true"), ("confirm", "true")));
        Assert.Equal(HttpStatusCode.Redirect, reactivate.StatusCode);
        Assert.True(await libraryDb.Books.AsNoTracking().Where(book => book.BookId == bookId)
            .Select(book => book.IsActive).SingleAsync());

        var issued = await SqlServerTestScope.IssueInNewSessionAsync(
            scope.ConnectionString, borrower.Id, copyId, librarian.Id, librarian.UserName!);
        Assert.True(issued.Succeeded, issued.ErrorMessage);
        var deleteCopyToken = await GetTokenAsync(client, $"/Librarian/DeleteCopy/{copyId}");
        var deleteCopy = await client.PostAsync($"/Librarian/DeleteCopy/{copyId}",
            Form(deleteCopyToken, ("confirm", "true")));
        Assert.Equal(HttpStatusCode.Redirect, deleteCopy.StatusCode);
        Assert.True(await libraryDb.BookCopies.AsNoTracking().AnyAsync(copy => copy.BookCopyId == copyId));

        Assert.True(await libraryDb.AuditLogs.AnyAsync(audit => audit.ActorUserId == librarian.Id
            && audit.EntityName == "Book" && audit.ActionType == "BookCreated"));
        Assert.True(await libraryDb.AuditLogs.AnyAsync(audit => audit.ActorUserId == librarian.Id
            && audit.EntityName == "BookCopy" && audit.ActionType == "PhysicalCopyCreated"));
        Assert.True(await libraryDb.AuditLogs.AnyAsync(audit => audit.ActorUserId == librarian.Id
            && audit.AffectedRecordId == bookId.ToString() && audit.ActionType == "BookDeactivated"));
    }

    private static async Task LoginAsync(HttpClient client, ApplicationUser user)
    {
        var token = await GetTokenAsync(client, "/Account/Login");
        var response = await client.PostAsync("/Account/Login", Form(token,
            ("UserName", user.UserName!), ("Password", "Stage13!TestPassword9"),
            ("RememberMe", "false"), ("ReturnUrl", string.Empty)));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static async Task<string> GetTokenAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Could not open {path} (HTTP {(int)response.StatusCode}).");
        var match = Regex.Match(html,
            "<input[^>]*name=\\\"__RequestVerificationToken\\\"[^>]*value=\\\"([^\\\"]+)\\\"",
            RegexOptions.IgnoreCase);
        Assert.True(match.Success, $"No antiforgery token was rendered by {path}.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static FormUrlEncodedContent Form(string token, params (string Name, string Value)[] values)
    {
        var fields = values.Select(value => new KeyValuePair<string, string>(value.Name, value.Value)).ToList();
        fields.Add(new KeyValuePair<string, string>("__RequestVerificationToken", token));
        return new FormUrlEncodedContent(fields);
    }

    private static int LastRouteInteger(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        var path = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString.Split('?')[0];
        return int.Parse(path.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1]);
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
