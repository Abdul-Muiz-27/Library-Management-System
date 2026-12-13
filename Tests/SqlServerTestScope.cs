using System.Data;
using Library_Management_System.Models;
using Library_Management_System.Models.Identity;
using Library_Management_System.Models.Library;
using Library_Management_System.Security;
using Library_Management_System.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Library_Management_System.Tests;

internal sealed class SqlServerTestScope : IAsyncDisposable
{
    public const string ConnectionEnvironmentVariable = "LIBRARY_TEST_CONNECTION_STRING";
    private const string RequiredDatabaseName = "LibraryManagementSystem_Test";
    private const string ForbiddenDatabaseName = "LibraryManagementSystem";

    private readonly ServiceProvider _services;
    private readonly IDataProtectionProvider _dataProtectionProvider = new EphemeralDataProtectionProvider();
    private readonly List<string> _userIds = [];
    private readonly List<int> _bookIds = [];
    private readonly List<int> _copyIds = [];
    private bool _disposed;

    private SqlServerTestScope(string connectionString)
    {
        ConnectionString = connectionString;
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddDbContext<ApplicationIdentityDbContext>(options => options.UseSqlServer(connectionString));
        collection.AddDbContext<LibraryDbContext>(options => options.UseSqlServer(connectionString));
        collection.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationIdentityDbContext>();
        _services = collection.BuildServiceProvider();

        IdentityDb = _services.GetRequiredService<ApplicationIdentityDbContext>();
        LibraryDb = _services.GetRequiredService<LibraryDbContext>();
        UserManager = _services.GetRequiredService<UserManager<ApplicationUser>>();
        RoleManager = _services.GetRequiredService<RoleManager<IdentityRole>>();
    }

    public string ConnectionString { get; }
    public ApplicationIdentityDbContext IdentityDb { get; }
    public LibraryDbContext LibraryDb { get; }
    public UserManager<ApplicationUser> UserManager { get; }
    public RoleManager<IdentityRole> RoleManager { get; }
    public IDataProtectionProvider DataProtectionProvider => _dataProtectionProvider;

    public void TrackUser(string userId)
    {
        if (!_userIds.Contains(userId, StringComparer.Ordinal)) _userIds.Add(userId);
    }

    public void TrackBook(int bookId)
    {
        if (!_bookIds.Contains(bookId)) _bookIds.Add(bookId);
    }

    public void TrackCopy(int copyId)
    {
        if (!_copyIds.Contains(copyId)) _copyIds.Add(copyId);
    }

    public static async Task<SqlServerTestScope> CreateAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"{ConnectionEnvironmentVariable} must identify the disposable SQL Server test database.");
        }

        var builder = new SqlConnectionStringBuilder(connectionString);
        if (!string.Equals(builder.InitialCatalog, RequiredDatabaseName, StringComparison.Ordinal)
            || string.Equals(builder.InitialCatalog, ForbiddenDatabaseName, StringComparison.Ordinal)
            || !builder.DataSource.Contains("localdb", StringComparison.OrdinalIgnoreCase)
            || !builder.IntegratedSecurity)
        {
            throw new InvalidOperationException(
                $"SQL integration tests require Windows-authenticated LocalDB catalog '{RequiredDatabaseName}'.");
        }

        var scope = new SqlServerTestScope(builder.ConnectionString);
        try
        {
            await scope.VerifyDatabaseAsync();
            await scope.EnsureRolesAsync();
            return scope;
        }
        catch
        {
            await scope.DisposeAsync();
            throw;
        }
    }

    public async Task<ApplicationUser> CreateUserAsync(string role, bool active = true)
    {
        var user = new ApplicationUser
        {
            UserName = $"stage13-{Guid.NewGuid():N}",
            Email = $"stage13-{Guid.NewGuid():N}@example.test",
            IsActive = active
        };
        var created = await UserManager.CreateAsync(user, "Stage13!TestPassword9");
        AssertIdentitySuccess(created);
        _userIds.Add(user.Id);

        var assigned = await UserManager.AddToRoleAsync(user, role);
        AssertIdentitySuccess(assigned);
        return user;
    }

    public async Task<BookCopy> CreateCopyAsync(decimal price = 100m)
    {
        var book = new Book
        {
            ISBN = $"T{Guid.NewGuid():N}"[..20],
            Title = "Stage 13 integration title",
            CurrentPrice = price,
            IsActive = true
        };
        LibraryDb.Books.Add(book);
        await LibraryDb.SaveChangesAsync();
        _bookIds.Add(book.BookId);

        var copy = new BookCopy
        {
            BookId = book.BookId,
            AccessionNumber = $"T{Guid.NewGuid():N}",
            Status = "Available"
        };
        LibraryDb.BookCopies.Add(copy);
        await LibraryDb.SaveChangesAsync();
        _copyIds.Add(copy.BookCopyId);
        return copy;
    }

    public BorrowingService CreateBorrowingService() => new(
        LibraryDb,
        IdentityDb,
        UserManager,
        new FineCalculationService());

    public FineManagementService CreateFineManagementService() => new(
        LibraryDb,
        IdentityDb,
        _dataProtectionProvider);

    public LibraryDbContext CreateLibraryContext() => new(
        new DbContextOptionsBuilder<LibraryDbContext>().UseSqlServer(ConnectionString).Options);

    public async Task<Borrowing> CreateOverdueBorrowingAsync(
        ApplicationUser borrower,
        ApplicationUser librarian,
        BookCopy copy,
        long overdueHours = 2)
    {
        return await CreateActiveBorrowingAsync(
            borrower, librarian, copy, DateTime.UtcNow.AddHours(-overdueHours));
    }

    public async Task<Borrowing> CreateActiveBorrowingAsync(
        ApplicationUser borrower,
        ApplicationUser librarian,
        BookCopy copy,
        DateTime dueAtUtc)
    {
        var issuedAt = dueAtUtc.AddDays(-14);
        var bookPrice = await LibraryDb.Books.AsNoTracking()
            .Where(book => book.BookId == copy.BookId)
            .Select(book => book.CurrentPrice)
            .SingleAsync();
        var borrowing = new Borrowing
        {
            BorrowerUserId = borrower.Id,
            BookCopyId = copy.BookCopyId,
            IssuedByUserId = librarian.Id,
            IssuedAtUtc = issuedAt,
            DueAtUtc = dueAtUtc,
            BookPriceSnapshot = bookPrice,
            FineRateSnapshot = 0.0005m,
            Status = "Active"
        };
        copy.Status = "Borrowed";
        LibraryDb.Borrowings.Add(borrowing);
        await LibraryDb.SaveChangesAsync();
        return borrowing;
    }

    public static async Task<BorrowingOperationResult> IssueInNewSessionAsync(
        string connectionString,
        string borrowerId,
        int copyId,
        string librarianId,
        string librarianName)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationIdentityDbContext>(options => options.UseSqlServer(connectionString));
        services.AddDbContext<LibraryDbContext>(options => options.UseSqlServer(connectionString));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationIdentityDbContext>();
        await using var provider = services.BuildServiceProvider();
        var identityDb = provider.GetRequiredService<ApplicationIdentityDbContext>();
        var libraryDb = provider.GetRequiredService<LibraryDbContext>();
        var userManager = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var service = new BorrowingService(libraryDb, identityDb, userManager, new FineCalculationService());
        return await service.IssueAsync(borrowerId, copyId, librarianId, librarianName);
    }

    public static async Task<BorrowingOperationResult> ReturnInNewSessionAsync(
        string connectionString,
        int borrowingId,
        string librarianId,
        string librarianName)
    {
        var services = CreateServiceCollection(connectionString);
        await using var provider = services.BuildServiceProvider();
        var identityDb = provider.GetRequiredService<ApplicationIdentityDbContext>();
        var libraryDb = provider.GetRequiredService<LibraryDbContext>();
        var userManager = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var service = new BorrowingService(libraryDb, identityDb, userManager, new FineCalculationService());
        return await service.ReturnAsync(borrowingId, librarianId, librarianName);
    }

    public static async Task<FinePaidResult> MarkPaidInNewSessionAsync(
        string connectionString,
        int fineId,
        string confirmationToken,
        string librarianId,
        string librarianName,
        IDataProtectionProvider dataProtectionProvider)
    {
        var services = CreateServiceCollection(connectionString);
        await using var provider = services.BuildServiceProvider();
        var identityDb = provider.GetRequiredService<ApplicationIdentityDbContext>();
        var libraryDb = provider.GetRequiredService<LibraryDbContext>();
        var service = new FineManagementService(libraryDb, identityDb, dataProtectionProvider);
        return await service.MarkPaidAsync(fineId, confirmationToken, librarianId, librarianName);
    }

    public static async Task<BorrowingOperationResult> IssueWithAuditFailureAsync(
        string connectionString,
        string borrowerId,
        int copyId,
        string librarianId,
        string librarianName)
    {
        var services = CreateServiceCollection(connectionString);
        await using var provider = services.BuildServiceProvider();
        var identityDb = provider.GetRequiredService<ApplicationIdentityDbContext>();
        var libraryOptions = new DbContextOptionsBuilder<LibraryDbContext>()
            .UseSqlServer(connectionString)
            .AddInterceptors(new ThrowOnAuditSaveInterceptor())
            .Options;
        await using var libraryDb = new LibraryDbContext(libraryOptions);
        var userManager = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var service = new BorrowingService(libraryDb, identityDb, userManager, new FineCalculationService());
        return await service.IssueAsync(borrowerId, copyId, librarianId, librarianName);
    }

    public async Task VerifyDatabaseAsync()
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        if (!string.Equals(connection.Database, RequiredDatabaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The SQL connection did not resolve to the isolated test database.");
        }

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DB_NAME(),
                (SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo')
                    AND name IN (N'Book',N'BookCopy',N'Borrowing',N'Fine',N'FineCharge',N'AuditLog')),
                (SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo') AND name LIKE N'AspNet%'),
                (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261211064502_InitialIdentity')
            """;
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()
            || reader.GetString(0) != RequiredDatabaseName
            || reader.GetInt32(1) != 6
            || reader.GetInt32(2) < 7
            || reader.GetInt32(3) != 1)
        {
            throw new InvalidOperationException("The isolated database is missing the approved application schema.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            await VerifyDatabaseAsync();
            await CleanupOwnedRowsAsync();
        }
        finally
        {
            await LibraryDb.DisposeAsync();
            await IdentityDb.DisposeAsync();
            await _services.DisposeAsync();
        }
    }

    private async Task EnsureRolesAsync()
    {
        foreach (var roleName in ApplicationRoles.All)
        {
            if (await RoleManager.RoleExistsAsync(roleName)) continue;
            var result = await RoleManager.CreateAsync(new IdentityRole(roleName));
            AssertIdentitySuccess(result);
        }
    }

    private static ServiceCollection CreateServiceCollection(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationIdentityDbContext>(options => options.UseSqlServer(connectionString));
        services.AddDbContext<LibraryDbContext>(options => options.UseSqlServer(connectionString));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationIdentityDbContext>();
        return services;
    }

    private async Task CleanupOwnedRowsAsync()
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        if (connection.Database != RequiredDatabaseName)
        {
            throw new InvalidOperationException("Refusing cleanup outside the isolated test database.");
        }

        await using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        foreach (var userId in _userIds)
        {
            await ExecuteAsync(connection, transaction, """
                DELETE FROM dbo.AuditLog
                WHERE ActorUserId = @id
                   OR AffectedRecordId IN (
                       SELECT CONVERT(nvarchar(100), BorrowingId) FROM dbo.Borrowing
                       WHERE BorrowerUserId = @id OR IssuedByUserId = @id OR ReceivedByUserId = @id)
                   OR AffectedRecordId IN (SELECT CONVERT(nvarchar(100), FineId) FROM dbo.Fine WHERE BorrowerUserId = @id);
                DELETE FROM dbo.FineCharge
                WHERE FineId IN (SELECT FineId FROM dbo.Fine WHERE BorrowerUserId = @id)
                   OR BorrowingId IN (SELECT BorrowingId FROM dbo.Borrowing
                       WHERE BorrowerUserId = @id OR IssuedByUserId = @id OR ReceivedByUserId = @id);
                DELETE FROM dbo.Fine WHERE BorrowerUserId = @id;
                DELETE FROM dbo.Borrowing
                WHERE BorrowerUserId = @id OR IssuedByUserId = @id OR ReceivedByUserId = @id;
                """, "@id", userId);
        }

        foreach (var copyId in _copyIds)
        {
            await ExecuteAsync(connection, transaction, """
                DELETE FROM dbo.AuditLog
                WHERE (EntityName = N'BookCopy' AND AffectedRecordId = CONVERT(nvarchar(100), @id))
                   OR AffectedRecordId IN (
                       SELECT CONVERT(nvarchar(100), FineId) FROM dbo.Fine WHERE BookCopyId = @id);
                DELETE FROM dbo.FineCharge WHERE FineId IN (SELECT FineId FROM dbo.Fine WHERE BookCopyId = @id);
                DELETE FROM dbo.Fine WHERE BookCopyId = @id;
                DELETE FROM dbo.Borrowing WHERE BookCopyId = @id;
                DELETE FROM dbo.BookCopy WHERE BookCopyId = @id;
                """, "@id", copyId);
        }

        foreach (var bookId in _bookIds)
        {
            await ExecuteAsync(connection, transaction,
                "DELETE FROM dbo.AuditLog WHERE EntityName=N'Book' AND AffectedRecordId=CONVERT(nvarchar(100),@id); DELETE FROM dbo.Book WHERE BookId=@id;",
                "@id", bookId);
        }

        await transaction.CommitAsync();

        foreach (var userId in _userIds)
        {
            await using var existsCommand = connection.CreateCommand();
            existsCommand.CommandText = "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.AspNetUsers WHERE Id = @id) THEN 1 ELSE 0 END";
            existsCommand.Parameters.AddWithValue("@id", userId);
            var stillExists = Convert.ToInt32(await existsCommand.ExecuteScalarAsync()) == 1;
            if (!stillExists) continue;

            var user = await UserManager.FindByIdAsync(userId);
            if (user is not null)
            {
                await IdentityDb.Entry(user).ReloadAsync();
                AssertIdentitySuccess(await UserManager.DeleteAsync(user));
            }
        }
    }

    private static async Task ExecuteAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string sql,
        string parameterName,
        object value)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue(parameterName, value);
        await command.ExecuteNonQueryAsync();
    }

    private static void AssertIdentitySuccess(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", result.Errors.Select(error => error.Code)));
        }
    }

    private sealed class ThrowOnAuditSaveInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<AuditLog>()
                    .Any(entry => entry.State == EntityState.Added) == true)
            {
                throw new InvalidOperationException("Injected audit persistence failure.");
            }

            return ValueTask.FromResult(result);
        }
    }
}
