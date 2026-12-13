using System.Data;
using Library_Management_System.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Library_Management_System.Security;

public static class AccountDataTransaction
{
    public static async Task<IDbContextTransaction> BeginAsync(
        ApplicationIdentityDbContext identityDb,
        LibraryDbContext libraryDb,
        CancellationToken cancellationToken = default)
    {
        libraryDb.Database.SetDbConnection(identityDb.Database.GetDbConnection());
        await identityDb.Database.OpenConnectionAsync(cancellationToken);

        var transaction = await identityDb.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await libraryDb.Database.UseTransactionAsync(
            transaction.GetDbTransaction(),
            cancellationToken);

        return transaction;
    }
}
