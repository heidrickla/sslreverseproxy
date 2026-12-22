using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SslReverseProxy.Core.Abstractions;
using SslReverseProxy.Core.Domain;
using SslReverseProxy.Infrastructure.Security;

namespace SslReverseProxy.Infrastructure.Persistence;

/// <summary>
/// Brings the database up to date at start. In Production it settles the API-key pepper, and an installation
/// with no user yet waits for its first administrator to come with a setup code (<see cref="SetupCode"/>).
/// </summary>
public static class DbBootstrapper
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(ct);
        await InstanceIdentity.GetAsync(db, scope.ServiceProvider.GetRequiredService<TimeProvider>(), ct);
    }

    public static async Task SettleProductionAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logger = Logger(scope);
        var pepper = scope.ServiceProvider.GetRequiredService<ApiKeyPepper>();
        if (pepper.Settle(keysExist: await db.ApiKeys.AnyAsync(ct)) is { } warning)
            logger.LogWarning("{Warning}", warning);
        if (pepper.IsShort)
            logger.LogWarning("The API-key pepper is shorter than {Bytes} bytes. A new one would invalidate every API key.", ApiKeyPepper.Bytes);
        if (!await db.Users.AnyAsync(ct))
            logger.LogWarning("This installation has no administrator yet. Make a one-time setup link with: ./install.sh link");
    }

    /// <summary>
    /// Development only: seeds an admin with an API key in a database that has no user. The key is written to the log
    /// once and offered to the local dev UI. A non-null <paramref name="demoUpstreamBase"/> adds <see cref="DemoSeeder"/> data.
    /// </summary>
    public static async Task SeedDevelopmentAsync(IServiceProvider services, string? demoUpstreamBase, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logger = Logger(scope);
        if (await db.Users.AnyAsync(ct))
            return;

        var admin = new User
        {
            Name = "Bootstrap Admin",
            Email = "admin@localhost",
            Role = Role.Admin,
            IsActive = true,
        };
        db.Users.Add(admin);
        await db.SaveChangesAsync(ct);

        var apiKeys = scope.ServiceProvider.GetRequiredService<IApiKeyService>();
        // The operator's way in: it follows the admin's role and does not expire. No role is above Admin, so
        // following it never widens the key.
        var issued = await apiKeys.CreateAsync(admin.Id, "bootstrap", expiresAt: null, scopes: null, ct);

        // Offered in memory so a local dev UI can claim it via /api/bootstrap-key.
        scope.ServiceProvider.GetRequiredService<BootstrapKeyBroker>().Offer(issued.PlaintextToken);

        logger.LogWarning(
            "Seeded bootstrap admin. One-time API key (store it now, it will not be shown again): {Token}",
            issued.PlaintextToken);

        if (demoUpstreamBase is not null)
        {
            var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
            await DemoSeeder.SeedAsync(db, demoUpstreamBase, admin.Name, now, ct);
            logger.LogInformation("Seeded demo data with upstreams at {UpstreamBase}.", demoUpstreamBase);
        }
    }

    private static ILogger Logger(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbBootstrapper");
}
