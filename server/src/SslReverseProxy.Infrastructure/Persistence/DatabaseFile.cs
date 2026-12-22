using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace SslReverseProxy.Infrastructure.Persistence;

/// <summary>Files that belong to the database and so live beside it: its volume, its copies, its lifetime.</summary>
public static class DatabaseFile
{
    public static string ConnectionString(IConfiguration config) =>
        config.GetConnectionString("AppDb") ?? "Data Source=sslrp.db";

    /// <summary>The database's path with <paramref name="suffix"/> added; null for a database in memory.</summary>
    public static string? Beside(IConfiguration config, string suffix)
    {
        var db = new SqliteConnectionStringBuilder(ConnectionString(config));
        return db.Mode == SqliteOpenMode.Memory || db.DataSource is "" or ":memory:"
            ? null
            : Path.GetFullPath(db.DataSource) + suffix;
    }

    /// <summary>Writes a file only this user can read, whole or not at all. Without <paramref name="replace"/> an existing file stays and this throws.</summary>
    public static void WritePrivate(string path, string content, bool replace)
    {
        var temp = $"{path}.{Guid.NewGuid():N}";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var file = new FileStream(temp, options))
            {
                file.Write(System.Text.Encoding.UTF8.GetBytes(content));
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, replace);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
