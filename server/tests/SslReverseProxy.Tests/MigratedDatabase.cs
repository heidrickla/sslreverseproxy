using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using SslReverseProxy.Infrastructure.Persistence;

namespace SslReverseProxy.Tests;

/// <summary>
/// A database file with every migration applied and no rows, copied for each host that starts on one.
/// Applying the migrations is most of a host's start, so they run once here. ProductionFactory and the
/// smaller factories still start from no file, as an installation does.
/// </summary>
internal static class MigratedDatabase
{
    private static readonly Lazy<byte[]> Template = new(() =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"sslrp-template-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
            using (var db = new AppDbContext(options)) db.Database.Migrate();
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    });

    /// <summary>The path of a new copy, which the caller deletes.</summary>
    public static string NewCopy(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"sslrp-{name}-{Guid.NewGuid():N}.db");
        File.WriteAllBytes(path, Template.Value);
        return path;
    }

    // Every SQL statement at Information level made the suite print over 100,000 lines.
    [ModuleInitializer]
    internal static void QuietSql() =>
        Environment.SetEnvironmentVariable("Logging__LogLevel__Microsoft.EntityFrameworkCore", "Warning");
}
