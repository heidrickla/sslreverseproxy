using Microsoft.EntityFrameworkCore;
using SslReverseProxy.Infrastructure.Persistence;
using SslReverseProxy.Infrastructure.Security;

namespace SslReverseProxy.Api;

/// <summary>
/// <c>setup-link</c>, run on the host next to the service: prints a link that lets its holder create
/// the first administrator, once, within an hour. The code is in the link's fragment, which a browser never sends.
/// </summary>
public static class SetupLinkCommand
{
    public const string Name = "setup-link";
    public const int AlreadySetUp = 3;

    public static async Task<int> RunAsync(IConfiguration config)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(DatabaseFile.ConnectionString(config)).Options;
        await using var db = new AppDbContext(options);
        if (await db.Users.AnyAsync())
        {
            Console.Error.WriteLine("This installation already has an administrator.");
            return AlreadySetUp;
        }
        var origin = (await db.Instance.AsNoTracking().SingleAsync()).ConsoleOrigin
            ?? (config.GetSection(ConsoleSettings.SectionName).Get<ConsoleSettings>() ?? new ConsoleSettings()).LocalOrigin;
        var code = new SetupCode(DatabaseFile.Beside(config, ".setup"), TimeProvider.System).Issue();
        Console.WriteLine($"{origin}/#setup={code}");
        return 0;
    }
}
