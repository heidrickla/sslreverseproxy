using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SslReverseProxy.Infrastructure.Persistence;

/// <summary>
/// Lets SQLite itself wait for another connection's write, retrying within milliseconds. Without it the provider
/// sleeps 150 ms before each retry, and every authenticated request writes when its key was used, so the
/// requests a page sends together queued up 150 ms apart.
/// </summary>
public sealed class LockWait : DbConnectionInterceptor
{
    // Past this the provider's own retries go on until the command times out.
    public const int Milliseconds = 1000;

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Set(connection);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Set(connection);
        return Task.CompletedTask;
    }

    // SQLite has no asynchronous I/O, so this returns without waiting either way.
    private static void Set(DbConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA busy_timeout = {Milliseconds}";
        command.ExecuteNonQuery();
    }
}
