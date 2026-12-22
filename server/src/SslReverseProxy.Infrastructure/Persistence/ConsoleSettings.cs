using Microsoft.EntityFrameworkCore;
using SslReverseProxy.Core.Domain;

namespace SslReverseProxy.Infrastructure.Persistence;

/// <summary>The <c>Console</c> section, which the installer writes.</summary>
public sealed class ConsoleSettings
{
    public const string SectionName = "Console";

    /// <summary>The name the console is served on, written over the stored one at each start. Empty leaves that to setup.</summary>
    public string? Domain { get; set; }

    /// <summary>The port on this computer the control plane is published on, for http://localhost.</summary>
    public int Port { get; set; } = 8080;

    public string LocalOrigin => ConsoleOrigin.Local(Port);

    /// <summary>True when the domain is set here, so setup does not ask for it.</summary>
    public bool Fixed => !string.IsNullOrWhiteSpace(Domain);

    /// <summary>Applies the section to the instance row and returns the address in use, with a warning when the domain was not taken.</summary>
    public async Task<(string? Origin, string? Warning)> ApplyAsync(AppDbContext db, CancellationToken ct = default)
    {
        var instance = await db.Instance.SingleAsync(ct);
        string? warning = null;
        var origin = ConsoleOrigin.WithPort(instance.ConsoleOrigin, Port);
        if (Fixed)
        {
            origin = ConsoleOrigin.FromDomain(Domain, out var problem)
                ?? throw new InvalidOperationException($"{SectionName}:{nameof(Domain)} is not usable. {problem}");
            // A rule serving the name now would be cut off, and the whole config refused over the clash.
            var host = ConsoleOrigin.ProxiedHost(origin)!;
            var rules = await db.Rules.AsNoTracking().Where(r => r.Enabled).ToListAsync(ct);
            if (rules.Any(r => CertificateNames.Normalize(r.Domain) == host))
            {
                origin = instance.ConsoleOrigin == origin ? null : instance.ConsoleOrigin;
                warning = $"{SectionName}:{nameof(Domain)} is not taken: a rule serves {host}. Disable or rename the rule, then restart.";
            }
        }
        if (origin != instance.ConsoleOrigin)
        {
            instance.ConsoleOrigin = origin;
            await db.SaveChangesAsync(ct);
        }
        return (origin, warning);
    }
}
