using Microsoft.EntityFrameworkCore;
using SslReverseProxy.Core.Domain;

namespace SslReverseProxy.Infrastructure.Persistence;

public static class ProxyPlanLoader
{
    /// <summary>The rows every generated config is built from.</summary>
    public static async Task<ProxyPlan> LoadProxyPlanAsync(this AppDbContext db, CancellationToken ct = default)
    {
        var rules = await db.Rules.AsNoTracking().ToListAsync(ct);
        var certificates = await db.Certificates.AsNoTracking().ToListAsync(ct);
        var instance = await db.Instance.AsNoTracking().SingleOrDefaultAsync(ct);
        return new ProxyPlan(rules, certificates.Select(CertificatePlan.From).ToList(),
            ConsoleOrigin.ProxiedHost(instance?.ConsoleOrigin), instance?.AcmeEmail);
    }

    /// <summary>The host Caddy serves this console on, which no rule may take; null when it does not.</summary>
    public static async Task<string?> ConsoleHostAsync(this AppDbContext db, CancellationToken ct = default) =>
        ConsoleOrigin.ProxiedHost(await db.Instance.AsNoTracking().Select(i => i.ConsoleOrigin).SingleOrDefaultAsync(ct));
}
